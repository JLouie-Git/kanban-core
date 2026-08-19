using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards.GetWorkspaceSummary;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Enums;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public sealed class GetBoardWorkspaceSummaryHandlerTests
    {
        private const string UserId = "user-123";
        private readonly Mock<IBoardRepository> _boardRepository;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetBoardWorkspaceSummaryHandler _handler;

        public GetBoardWorkspaceSummaryHandlerTests()
        {
            _boardRepository = new Mock<IBoardRepository>();
            _projectRepository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(UserId);

            _handler = new GetBoardWorkspaceSummaryHandler(
                _boardRepository.Object,
                _projectRepository.Object,
                _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnSlimBoardWorkspaceSummary()
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();
            var summary = new BoardWorkspaceSummaryReadModel(
                boardId,
                projectId,
                "Sprint Board",
                DateTime.UtcNow.Date.AddDays(-1),
                DateTime.UtcNow.Date.AddDays(1),
                true,
                true);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _boardRepository.Setup(x => x.GetBoardWorkspaceSummaryForUserAsync(projectId, boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(summary);

            var result = await _handler.HandleAsync(projectId, boardId, CancellationToken.None);

            result.Should().BeEquivalentTo(new GetBoardWorkspaceSummaryResponse(
                boardId,
                projectId,
                "Sprint Board",
                true,
                true,
                true,
                true,
                BoardStatus.Ongoing));
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsNotFoundOrNotAccessible()
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _boardRepository.Setup(x => x.GetBoardWorkspaceSummaryForUserAsync(projectId, boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((BoardWorkspaceSummaryReadModel?)null);

            var act = async () => await _handler.HandleAsync(projectId, boardId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("Board not found.");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConflict_WhenProjectIsInactiveAndRequestorIsNotOwner()
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, false));
            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = async () => await _handler.HandleAsync(projectId, boardId, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Project is inactive.");

            _boardRepository.Verify(x => x.GetBoardWorkspaceSummaryForUserAsync(
                It.IsAny<Guid>(),
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
