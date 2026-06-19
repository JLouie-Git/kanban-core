using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Boards.GetList;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public class GetBoardsHandlerTests
    {
        private const string UserId = "user-123";
        private readonly Mock<IBoardRepository> _boardRepository;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetBoardsHandler _handler;

        public GetBoardsHandlerTests()
        {
            _boardRepository = new Mock<IBoardRepository>();
            _projectRepository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(UserId);

            _handler = new GetBoardsHandler(
                _boardRepository.Object,
                _projectRepository.Object,
                _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnBoardsWithComputedStatus()
        {
            var projectId = Guid.NewGuid();
            var board = new Board(
                projectId,
                "Sprint Board",
                "Delivery work",
                DateTime.UtcNow.Date.AddDays(-1),
                DateTime.UtcNow.Date.AddDays(1));

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _boardRepository.Setup(x => x.GetBoardsForUserAsync(projectId, UserId, 1, 20, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<BoardListItemReadModel>(
                    new List<BoardListItemReadModel>
                    {
                        new(
                            board.Id,
                            board.Name,
                            board.StartDate,
                            board.EndDate,
                            board.IsActive,
                            3)
                    },
                    1,
                    20,
                    1,
                    1));

            var result = await _handler.HandleAsync(projectId, new PaginationRequest(), CancellationToken.None);

            result.Should().BeEquivalentTo(new PagedResponse<GetBoardListItemResponse>(
                new[]
                {
                    new GetBoardListItemResponse(
                        board.Id,
                        board.Name,
                        board.StartDate,
                        board.EndDate,
                        BoardStatus.Ongoing,
                        board.IsActive,
                        3)
                },
                1,
                20,
                1,
                1));
        }

        [Fact]
        public async Task HandleAsync_ShouldUseRequestedPagination()
        {
            var projectId = Guid.NewGuid();

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _boardRepository.Setup(x => x.GetBoardsForUserAsync(projectId, UserId, 2, 5, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<BoardListItemReadModel>(
                    Array.Empty<BoardListItemReadModel>(),
                    2,
                    5,
                    7,
                    2));

            var result = await _handler.HandleAsync(projectId, new PaginationRequest(2, 5), CancellationToken.None);

            result.Page.Should().Be(2);
            result.PageSize.Should().Be(5);
            result.TotalCount.Should().Be(7);
            result.TotalPages.Should().Be(2);

            _boardRepository.Verify(x => x.GetBoardsForUserAsync(projectId, UserId, 2, 5, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnBoards_WhenProjectIsAccessible()
        {
            var projectId = Guid.NewGuid();

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _boardRepository.Setup(x => x.GetBoardsForUserAsync(projectId, UserId, 1, 20, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<BoardListItemReadModel>(
                    Array.Empty<BoardListItemReadModel>(),
                    1,
                    20,
                    0,
                    0));

            var result = await _handler.HandleAsync(projectId, new PaginationRequest(), CancellationToken.None);

            result.Items.Should().BeEmpty();
            _boardRepository.Verify(x => x.GetBoardsForUserAsync(projectId, UserId, 1, 20, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnBoards_WhenProjectIsInactiveAndRequestorIsOwner()
        {
            var projectId = Guid.NewGuid();

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, false));
            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _boardRepository.Setup(x => x.GetBoardsForUserAsync(projectId, UserId, 1, 20, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<BoardListItemReadModel>(
                    Array.Empty<BoardListItemReadModel>(),
                    1,
                    20,
                    0,
                    0));

            var result = await _handler.HandleAsync(projectId, new PaginationRequest(), CancellationToken.None);

            result.Items.Should().BeEmpty();
            _boardRepository.Verify(x => x.GetBoardsForUserAsync(projectId, UserId, 1, 20, It.IsAny<CancellationToken>()), Times.Once);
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

            _boardRepository.Verify(x => x.GetBoardsForUserAsync(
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

            _boardRepository.Verify(x => x.GetBoardsForUserAsync(
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenPaginationIsInvalid()
        {
            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), new PaginationRequest(0, 20), CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentOutOfRangeException>()
                .WithMessage("*Page must be greater than or equal to 1*");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIdIsEmpty()
        {
            var act = async () => await _handler.HandleAsync(Guid.Empty, new PaginationRequest(), CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*Project ID is required*");
        }
    }
}
