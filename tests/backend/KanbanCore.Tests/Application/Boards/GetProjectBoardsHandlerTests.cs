using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Boards.GetProjectList;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Enums;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public sealed class GetProjectBoardsHandlerTests
    {
        private const string UserId = "user-123";
        private readonly Mock<IBoardRepository> _boardRepository;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetProjectBoardsHandler _handler;

        public GetProjectBoardsHandlerTests()
        {
            _boardRepository = new Mock<IBoardRepository>();
            _projectRepository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(UserId);

            _handler = new GetProjectBoardsHandler(
                _boardRepository.Object,
                _projectRepository.Object,
                _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnLightweightProjectBoardList()
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();
            var startDate = DateTime.UtcNow.Date.AddDays(-1);
            var endDate = DateTime.UtcNow.Date.AddDays(1);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _boardRepository.Setup(x => x.GetProjectBoardListForUserAsync(projectId, UserId, 1, 20, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<ProjectBoardListItemReadModel>(
                    new[]
                    {
                        new ProjectBoardListItemReadModel(
                            boardId,
                            "Sprint Board",
                            startDate,
                            endDate,
                            true,
                            4)
                    },
                    1,
                    20,
                    1,
                    1));

            var result = await _handler.HandleAsync(projectId, new PaginationRequest(), CancellationToken.None);

            result.Should().BeEquivalentTo(new PagedResponse<GetProjectBoardListItemResponse>(
                new[]
                {
                    new GetProjectBoardListItemResponse(
                        boardId,
                        "Sprint Board",
                        startDate,
                        endDate,
                        BoardStatus.Ongoing,
                        true,
                        4)
                },
                1,
                20,
                1,
                1));
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConflict_WhenProjectIsInactiveAndRequestorIsNotOwner()
        {
            var projectId = Guid.NewGuid();

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, false));
            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = async () => await _handler.HandleAsync(projectId, new PaginationRequest(), CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Project is inactive.");

            _boardRepository.Verify(x => x.GetProjectBoardListForUserAsync(
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenProjectIsNotAccessible()
        {
            var projectId = Guid.NewGuid();

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = async () => await _handler.HandleAsync(projectId, new PaginationRequest(), CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("Project not found.");
        }
    }
}
