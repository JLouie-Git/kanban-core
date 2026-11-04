using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks.Delete;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;
using KanbanCore.Tests.Common;

namespace KanbanCore.Tests.Application.Tasks
{
    public class DeleteTaskHandlerTests
    {
        private const string OwnerId = "owner-user";
        private readonly Mock<ITaskRepository> _taskRepository;
        private readonly DeleteTaskHandler _handler;

        public DeleteTaskHandlerTests()
        {
            _taskRepository = new Mock<ITaskRepository>();
            var currentUser = new Mock<ICurrentUser>();
            currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new DeleteTaskHandler(currentUser.Object, _taskRepository.Object,
                Mock.Of<IBoardChangeNotifier>(), new TestKanbanUnitOfWork(), Mock.Of<IActivityRepository>(), Mock.Of<IActivityRecorder>());
        }

        [Fact]
        public async Task HandleAsync_ShouldDeleteTask_WhenRequestIsValid()
        {
            var (_, board, _, _, task) = CreateBoardWithTask();
            const uint version = 7;

            _taskRepository.Setup(x => x.GetTaskForDeletionAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskDeletionContext(task, false, false));
            _taskRepository.Setup(x => x.DeleteAndCompactAsync(task, version, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(board.Id, task.Id, version, CancellationToken.None);

            _taskRepository.Verify(x => x.DeleteAndCompactAsync(task, version, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTaskHasSignificantActivity()
        {
            var (_, board, _, _, task) = CreateBoardWithTask();
            _taskRepository.Setup(x => x.GetTaskForDeletionAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskDeletionContext(task, false, true));

            var act = () => _handler.HandleAsync(board.Id, task.Id, 1, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Tasks with significant activity history cannot be permanently deleted.");
            _taskRepository.Verify(x => x.DeleteAndCompactAsync(It.IsAny<TaskItem>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTaskIsActive()
        {
            var (_, board, _, _, task) = CreateBoardWithTask();
            task.SetActiveState(true);

            _taskRepository.Setup(x => x.GetTaskForDeletionAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskDeletionContext(task, false, false));

            var act = async () => await _handler.HandleAsync(board.Id, task.Id, 1, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Task must be inactive before it can be permanently deleted.");
            _taskRepository.Verify(x => x.DeleteAndCompactAsync(It.IsAny<TaskItem>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTaskHasComments()
        {
            var (_, board, _, _, task) = CreateBoardWithTask();

            _taskRepository.Setup(x => x.GetTaskForDeletionAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskDeletionContext(task, true, false));

            var act = async () => await _handler.HandleAsync(board.Id, task.Id, 1, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Tasks with comments or replies cannot be permanently deleted.");
            _taskRepository.Verify(x => x.DeleteAndCompactAsync(It.IsAny<TaskItem>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTaskIsMissingOrNotAccessible()
        {
            var boardId = Guid.NewGuid();
            var taskId = Guid.NewGuid();

            _taskRepository.Setup(x => x.GetTaskForDeletionAsync(boardId, taskId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((TaskDeletionContext?)null);

            var act = async () => await _handler.HandleAsync(boardId, taskId, 1, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Task not found*");
            _taskRepository.Verify(x => x.DeleteAndCompactAsync(It.IsAny<TaskItem>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var (project, board, _, _, task) = CreateBoardWithTask();
            project.Deactivate();

            _taskRepository.Setup(x => x.GetTaskForDeletionAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskDeletionContext(task, false, false));

            var act = async () => await _handler.HandleAsync(board.Id, task.Id, 1, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Project is inactive*");
            _taskRepository.Verify(x => x.DeleteAndCompactAsync(It.IsAny<TaskItem>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsInactive()
        {
            var (_, board, _, _, task) = CreateBoardWithTask();
            board.Deactivate();

            _taskRepository.Setup(x => x.GetTaskForDeletionAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskDeletionContext(task, false, false));

            var act = async () => await _handler.HandleAsync(board.Id, task.Id, 1, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Board is inactive*");
            _taskRepository.Verify(x => x.DeleteAndCompactAsync(It.IsAny<TaskItem>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldPropagateConcurrencyConflict()
        {
            var (_, board, _, _, task) = CreateBoardWithTask();
            const uint version = 11;

            _taskRepository.Setup(x => x.GetTaskForDeletionAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskDeletionContext(task, false, false));
            _taskRepository.Setup(x => x.DeleteAndCompactAsync(task, version, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ConcurrencyException("Task was modified by another user."));

            var act = async () => await _handler.HandleAsync(board.Id, task.Id, version, CancellationToken.None);

            await act.Should().ThrowAsync<ConcurrencyException>()
                .WithMessage("*modified by another user*");
        }

        private static (Project Project, Board Board, Column Column, Status Status, TaskItem Task) CreateBoardWithTask()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");
            var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow.AddDays(1));
            task.SetActiveState(false);

            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            typeof(TaskItem).GetProperty(nameof(TaskItem.Board))!.SetValue(task, board);

            return (project, board, column, status, task);
        }
    }
}
