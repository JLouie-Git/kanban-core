using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Columns.Update;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Columns
{
    public class UpdateColumnHandlerTests
    {
        private const string OwnerId = "owner-user";
        private readonly Mock<IColumnRepository> _columnRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly UpdateColumnHandler _handler;

        public UpdateColumnHandlerTests()
        {
            _columnRepository = new Mock<IColumnRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new UpdateColumnHandler(_columnRepository.Object, _currentUser.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldUpdateColumn_WhenRequestIsValid()
        {
            var (_, board, column) = CreateOwnedColumn();
            const uint version = 9;
            var request = new UpdateColumnRequest("  Ready  ", version);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);
            _columnRepository.Setup(x => x.ColumnNameExistsAsync(board.Id, "Ready", column.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _columnRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(board.Id, column.Id, request, CancellationToken.None);

            column.Name.Should().Be("Ready");
            column.NormalizedName.Should().Be("READY");
            _columnRepository.Verify(x => x.SetOriginalXmin(column, version), Times.Once);
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HandleAsync_ShouldThrow_WhenNameIsMissing(string? name)
        {
            var request = new UpdateColumnRequest(name!, 1);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*required*");
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenNameIsTooLong()
        {
            var (_, board, column) = CreateOwnedColumn();
            var request = new UpdateColumnRequest(new string('A', ColumnConstants.NameMaxLength + 1), 1);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);
            _columnRepository.Setup(x => x.ColumnNameExistsAsync(board.Id, request.Name, column.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = async () => await _handler.HandleAsync(board.Id, column.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage($"*{ColumnConstants.NameMaxLength}*");
            _columnRepository.Verify(x => x.SetOriginalXmin(It.IsAny<Column>(), It.IsAny<uint>()), Times.Never);
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenColumnIsNotOwnedOrMissing()
        {
            var columnId = Guid.NewGuid();
            var request = new UpdateColumnRequest("Ready", 1);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(columnId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Column?)null);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), columnId, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenColumnDoesNotBelongToBoard()
        {
            var (_, board, column) = CreateOwnedColumn();
            var request = new UpdateColumnRequest("Ready", 1);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), column.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
            _columnRepository.Verify(x => x.ColumnNameExistsAsync(board.Id, It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var (project, _, column) = CreateOwnedColumn();
            project.Deactivate();
            var request = new UpdateColumnRequest("Ready", 1);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);

            var act = async () => await _handler.HandleAsync(column.BoardId, column.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Project is inactive*");
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsInactive()
        {
            var (_, _, column) = CreateOwnedColumn();
            column.Board.Deactivate();
            var request = new UpdateColumnRequest("Ready", 1);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);

            var act = async () => await _handler.HandleAsync(column.BoardId, column.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Board is inactive*");
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenNoChangesDetected()
        {
            var (_, _, column) = CreateOwnedColumn();
            var request = new UpdateColumnRequest("  Backlog  ", 1);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);

            var act = async () => await _handler.HandleAsync(column.BoardId, column.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidInputException>()
                .WithMessage("*No changes*");
            _columnRepository.Verify(x => x.ColumnNameExistsAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenColumnNameAlreadyExistsOnBoard()
        {
            var (_, board, column) = CreateOwnedColumn();
            var request = new UpdateColumnRequest("done", 1);

            _columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);
            _columnRepository.Setup(x => x.ColumnNameExistsAsync(board.Id, "done", column.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var act = async () => await _handler.HandleAsync(board.Id, column.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*already exists*");
            _columnRepository.Verify(x => x.SetOriginalXmin(It.IsAny<Column>(), It.IsAny<uint>()), Times.Never);
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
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
