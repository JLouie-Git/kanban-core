using KanbanCore.Application.Features.Boards.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Columns.GetList;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public class GetColumnsHandlerTests
    {
        private const string UserId = "user-123";
        private readonly Mock<IBoardReadAccessService> _boardReadAccessService;
        private readonly Mock<IColumnRepository> _columnRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetColumnsHandler _handler;

        public GetColumnsHandlerTests()
        {
            _boardReadAccessService = new Mock<IBoardReadAccessService>();
            _columnRepository = new Mock<IColumnRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(UserId);
            _boardReadAccessService.Setup(x => x.EnsureCanReadBoardAsync(
                    It.IsAny<Guid>(),
                    UserId,
                    "Board not found.",
                    It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            _handler = new GetColumnsHandler(
                _boardReadAccessService.Object,
                _columnRepository.Object,
                _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnColumnsInRepositoryOrder()
        {
            var boardId = Guid.NewGuid();
            var firstColumnId = Guid.NewGuid();
            var secondColumnId = Guid.NewGuid();

            _columnRepository.Setup(x => x.GetColumnsForBoardForUserAsync(boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<ColumnListItemReadModel>
                {
                    new(firstColumnId, boardId, "Backlog", 1, 11),
                    new(secondColumnId, boardId, "Done", 2, 12)
                });

            var result = await _handler.HandleAsync(boardId, CancellationToken.None);

            result.Should().Equal(
                new GetColumnListItemResponse(firstColumnId, boardId, "Backlog", 1, 11),
                new GetColumnListItemResponse(secondColumnId, boardId, "Done", 2, 12));
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnEmptyList_WhenBoardHasNoColumns()
        {
            var boardId = Guid.NewGuid();

            _columnRepository.Setup(x => x.GetColumnsForBoardForUserAsync(boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<ColumnListItemReadModel>());

            var result = await _handler.HandleAsync(boardId, CancellationToken.None);

            result.Should().BeEmpty();
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenBoardIsMissingOrNotAccessible()
        {
            var boardId = Guid.NewGuid();

            _columnRepository.Setup(x => x.GetColumnsForBoardForUserAsync(boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((IReadOnlyList<ColumnListItemReadModel>?)null);

            var act = async () => await _handler.HandleAsync(boardId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("Board not found.");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConflict_WhenProjectIsInactive()
        {
            var boardId = Guid.NewGuid();

            _boardReadAccessService.Setup(x => x.EnsureCanReadBoardAsync(
                    boardId,
                    UserId,
                    "Board not found.",
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ConflictException("Project is inactive."));

            var act = async () => await _handler.HandleAsync(boardId, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Project is inactive.");

            _columnRepository.Verify(x => x.GetColumnsForBoardForUserAsync(
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIdIsEmpty()
        {
            var act = async () => await _handler.HandleAsync(Guid.Empty, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*Board ID is required*");

            _columnRepository.Verify(x => x.GetColumnsForBoardForUserAsync(
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
