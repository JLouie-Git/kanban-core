using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Columns.Reorder;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Columns
{
    public class ReorderColumnHandlerTests
    {
        private const string OwnerId = "owner-user";
        private readonly Mock<IColumnRepository> _columnRepository;
        private readonly ReorderColumnHandler _handler;

        public ReorderColumnHandlerTests()
        {
            _columnRepository = new Mock<IColumnRepository>();
            var currentUser = new Mock<ICurrentUser>();
            currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new ReorderColumnHandler(_columnRepository.Object, currentUser.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldReorderColumn_WhenRequestIsValid()
        {
            var (_, board, column) = CreateOwnedColumn();
            var request = new ReorderColumnRequest(3, 12);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);
            _columnRepository.Setup(x => x.ReorderAsync(column, request.Order, request.Version, It.IsAny<CancellationToken>()))
                .ReturnsAsync((ColumnReorderResult?)null);

            await _handler.HandleAsync(board.Id, column.Id, request, CancellationToken.None);

            _columnRepository.Verify(x => x.ReorderAsync(column, 3, 12, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public async Task HandleAsync_ShouldThrow_WhenOrderIsLessThanOne(int order)
        {
            var request = new ReorderColumnRequest(order, 1);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*greater than or equal to 1*");
            _columnRepository.Verify(x => x.ReorderAsync(It.IsAny<Column>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenColumnIsNotOwnedOrMissing()
        {
            var columnId = Guid.NewGuid();
            var request = new ReorderColumnRequest(1, 1);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(columnId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Column?)null);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), columnId, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
            _columnRepository.Verify(x => x.ReorderAsync(It.IsAny<Column>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenColumnDoesNotBelongToBoard()
        {
            var (_, _, column) = CreateOwnedColumn();
            var request = new ReorderColumnRequest(1, 1);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), column.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
            _columnRepository.Verify(x => x.ReorderAsync(It.IsAny<Column>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var (project, board, column) = CreateOwnedColumn();
            project.Deactivate();
            var request = new ReorderColumnRequest(1, 1);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);

            var act = async () => await _handler.HandleAsync(board.Id, column.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Project is inactive*");
            _columnRepository.Verify(x => x.ReorderAsync(It.IsAny<Column>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsInactive()
        {
            var (_, board, column) = CreateOwnedColumn();
            board.Deactivate();
            var request = new ReorderColumnRequest(1, 1);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);

            var act = async () => await _handler.HandleAsync(board.Id, column.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Board is inactive*");
            _columnRepository.Verify(x => x.ReorderAsync(It.IsAny<Column>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldTranslateOrderAllocationConflict_ToConcurrencyException()
        {
            var (_, board, column) = CreateOwnedColumn();
            var request = new ReorderColumnRequest(2, 1);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);
            _columnRepository.Setup(x => x.ReorderAsync(column, request.Order, request.Version, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ColumnOrderAllocationException());

            var act = async () => await _handler.HandleAsync(board.Id, column.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConcurrencyException>()
                .WithMessage("*order was modified*");
        }

        private static (Project Project, Board Board, Column Column) CreateOwnedColumn()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);

            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            typeof(Column).GetProperty(nameof(Column.Board))!.SetValue(column, board);

            return (project, board, column);
        }
    }
}
