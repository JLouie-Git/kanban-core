using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks.Position;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Tasks
{
    public class UpdateTaskPositionHandlerTests
    {
        private const string OwnerId = "owner-user";
        private readonly Mock<IColumnRepository> _columnRepository;
        private readonly Mock<ITaskRepository> _taskRepository;
        private readonly UpdateTaskPositionHandler _handler;

        public UpdateTaskPositionHandlerTests()
        {
            _columnRepository = new Mock<IColumnRepository>();
            _taskRepository = new Mock<ITaskRepository>();
            var currentUser = new Mock<ICurrentUser>();
            currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new UpdateTaskPositionHandler(currentUser.Object, _columnRepository.Object, _taskRepository.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldMoveTaskPosition_WhenRequestIsValid()
        {
            var (_, board, sourceColumn, targetColumn, _, task) = CreateBoardWithTask();
            var request = new UpdateTaskPositionRequest(targetColumn.Id, 2, 12);

            _taskRepository.Setup(x => x.GetTaskForUpdateAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);
            _taskRepository.Setup(x => x.GetWorkflowStateAsync(task.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new TaskWorkflowState(task.Id, task.Title, board.ProjectId, board.Project.Name,
                    board.Id, board.Name, task.ColumnId, sourceColumn.Name, task.StatusId, "Open",
                    KanbanCore.Domain.Enums.StatusOutcome.None, null, null));
            _columnRepository.Setup(x => x.ColumnExistsForBoardAsync(board.Id, targetColumn.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _taskRepository.Setup(x => x.MoveToPositionAsync(task, request.TargetColumnId, request.Order, request.Version, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(board.Id, task.Id, request, CancellationToken.None);

            _taskRepository.Verify(x => x.MoveToPositionAsync(task, targetColumn.Id, 2, 12, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public async Task HandleAsync_ShouldThrow_WhenOrderIsLessThanOne(int order)
        {
            var request = new UpdateTaskPositionRequest(Guid.NewGuid(), order, 1);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*greater than or equal to 1*");
            _taskRepository.Verify(x => x.MoveToPositionAsync(It.IsAny<TaskItem>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTaskIsMissingOrNotAccessible()
        {
            var columnId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var request = new UpdateTaskPositionRequest(Guid.NewGuid(), 1, 1);

            _taskRepository.Setup(x => x.GetTaskForUpdateAsync(columnId, taskId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((TaskItem?)null);

            var act = async () => await _handler.HandleAsync(columnId, taskId, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Task not found*");
            _taskRepository.Verify(x => x.MoveToPositionAsync(It.IsAny<TaskItem>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTargetColumnDoesNotBelongToBoard()
        {
            var (_, board, sourceColumn, targetColumn, _, task) = CreateBoardWithTask();
            var request = new UpdateTaskPositionRequest(targetColumn.Id, 1, 1);

            _taskRepository.Setup(x => x.GetTaskForUpdateAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);
            _columnRepository.Setup(x => x.ColumnExistsForBoardAsync(board.Id, targetColumn.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = async () => await _handler.HandleAsync(board.Id, task.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Column not found*");
            _taskRepository.Verify(x => x.MoveToPositionAsync(It.IsAny<TaskItem>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var (project, _, sourceColumn, targetColumn, _, task) = CreateBoardWithTask();
            project.Deactivate();
            var request = new UpdateTaskPositionRequest(targetColumn.Id, 1, 1);

            _taskRepository.Setup(x => x.GetTaskForUpdateAsync(task.BoardId, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);

            var act = async () => await _handler.HandleAsync(task.BoardId, task.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Project is inactive*");
            _taskRepository.Verify(x => x.MoveToPositionAsync(It.IsAny<TaskItem>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsInactive()
        {
            var (_, board, _, targetColumn, _, task) = CreateBoardWithTask();
            board.Deactivate();
            var request = new UpdateTaskPositionRequest(targetColumn.Id, 1, 1);

            _taskRepository.Setup(x => x.GetTaskForUpdateAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);

            var act = async () => await _handler.HandleAsync(board.Id, task.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Board is inactive*");
            _columnRepository.Verify(
                x => x.ColumnExistsForBoardAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
                Times.Never);
            _taskRepository.Verify(x => x.MoveToPositionAsync(It.IsAny<TaskItem>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldPropagateConcurrencyConflict()
        {
            var (_, board, sourceColumn, targetColumn, _, task) = CreateBoardWithTask();
            var request = new UpdateTaskPositionRequest(targetColumn.Id, 2, 12);

            _taskRepository.Setup(x => x.GetTaskForUpdateAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);
            _columnRepository.Setup(x => x.ColumnExistsForBoardAsync(board.Id, targetColumn.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _taskRepository.Setup(x => x.MoveToPositionAsync(task, request.TargetColumnId, request.Order, request.Version, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ConcurrencyException("Task was modified by another user."));

            var act = async () => await _handler.HandleAsync(board.Id, task.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConcurrencyException>()
                .WithMessage("*modified by another user*");
        }

        private static (Project Project, Board Board, Column SourceColumn, Column TargetColumn, Status Status, TaskItem Task) CreateBoardWithTask()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var sourceColumn = new Column(board.Id, "Backlog", 1);
            var targetColumn = new Column(board.Id, "Doing", 2);
            var status = new Status(board.Id, "Open");
            var task = new TaskItem(board.Id, sourceColumn.Id, status.Id, "Task", 1, DateTime.UtcNow.AddDays(1));

            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            typeof(TaskItem).GetProperty(nameof(TaskItem.Board))!.SetValue(task, board);

            return (project, board, sourceColumn, targetColumn, status, task);
        }
    }
}
