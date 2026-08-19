using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards.GetDrawerDetails;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Enums;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public sealed class GetBoardDrawerDetailsHandlerTests
    {
        private const string UserId = "user-123";
        private readonly Mock<IBoardRepository> _boardRepository;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetBoardDrawerDetailsHandler _handler;

        public GetBoardDrawerDetailsHandlerTests()
        {
            _boardRepository = new Mock<IBoardRepository>();
            _projectRepository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(UserId);

            _handler = new GetBoardDrawerDetailsHandler(
                _boardRepository.Object,
                _projectRepository.Object,
                _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnDrawerOnlyBoardDetails()
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();
            var startDate = DateTime.UtcNow.Date.AddDays(-1);
            var endDate = DateTime.UtcNow.Date.AddDays(1);
            var createdAt = DateTime.UtcNow.Date.AddDays(-10);
            var updatedAt = DateTime.UtcNow.Date;

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _boardRepository.Setup(x => x.GetBoardDrawerDetailsForUserAsync(projectId, boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BoardDrawerDetailsReadModel(
                    boardId,
                    "Sprint Board",
                    "Delivery work",
                    startDate,
                    endDate,
                    true,
                    createdAt,
                    updatedAt,
                    5));

            var result = await _handler.HandleAsync(projectId, boardId, CancellationToken.None);

            result.Should().BeEquivalentTo(new GetBoardDrawerDetailsResponse(
                boardId,
                "Sprint Board",
                "Delivery work",
                startDate,
                endDate,
                true,
                BoardStatus.Ongoing,
                createdAt,
                updatedAt,
                5));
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
            _boardRepository.Setup(x => x.GetBoardDrawerDetailsForUserAsync(projectId, boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((BoardDrawerDetailsReadModel?)null);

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

            _boardRepository.Verify(x => x.GetBoardDrawerDetailsForUserAsync(
                It.IsAny<Guid>(),
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
