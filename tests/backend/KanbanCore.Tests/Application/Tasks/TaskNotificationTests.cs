using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks;
using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Application.Features.Tasks.ActiveState;
using KanbanCore.Application.Features.Tasks.Delete;
using KanbanCore.Application.Features.Tasks.Position;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Tasks;

public sealed class TaskNotificationTests
{
    [Theory]
    [InlineData("created")]
    [InlineData("updated")]
    [InlineData("reactivated")]
    [InlineData("deactivated")]
    [InlineData("deleted")]
    [InlineData("moved")]
    [InlineData("reordered")]
    [InlineData("move-and-reorder")]
    [InlineData("status-changed")]
    public async Task SuccessfulMutation_NotifiesOnlyAfterCommit_EvenIfRequestIsCancelled(string operation)
    {
        var context = new TestContext(operation);
        using var request = new CancellationTokenSource();
        var committed = false;
        context.Persistence(() => { committed = true; request.Cancel(); return Task.CompletedTask; });
        context.Notifier.Setup(n => n.NotifyAsync(It.IsAny<BoardTasksChanged>(), CancellationToken.None))
            .Callback<BoardTasksChanged, CancellationToken>((hint, _) =>
            {
                committed.Should().BeTrue();
                var reason = operation switch
                {
                    "reordered" or "move-and-reorder" => BoardTaskChangeReasons.Moved,
                    "status-changed" => BoardTaskChangeReasons.Updated,
                    _ => operation
                };
                hint.Should().Be(new BoardTasksChanged(context.Board.ProjectId, context.Board.Id, context.PersistedTaskId, reason));
            }).Returns(Task.CompletedTask);

        await context.Mutate(request.Token);

        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardTasksChanged>(), CancellationToken.None), Times.Once);
    }

    [Theory]
    [InlineData("created")]
    [InlineData("updated")]
    [InlineData("reactivated")]
    [InlineData("deactivated")]
    [InlineData("deleted")]
    [InlineData("moved")]
    [InlineData("reordered")]
    [InlineData("move-and-reorder")]
    [InlineData("status-changed")]
    public async Task FailedPersistence_DoesNotPublish(string operation)
    {
        var context = new TestContext(operation);
        context.Persistence(() => Task.FromException(new ConcurrencyException("Concurrent change.")));
        await FluentActions.Awaiting(() => context.Mutate(CancellationToken.None)).Should().ThrowAsync<ConcurrencyException>();
        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardTasksChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("created")]
    [InlineData("updated")]
    [InlineData("reactivated")]
    [InlineData("deactivated")]
    [InlineData("deleted")]
    [InlineData("moved")]
    [InlineData("reordered")]
    [InlineData("move-and-reorder")]
    [InlineData("status-changed")]
    public async Task InactiveBoard_DoesNotPublish(string operation)
    {
        var context = new TestContext(operation);
        context.Board.Deactivate();
        await FluentActions.Awaiting(() => context.Mutate(CancellationToken.None)).Should().ThrowAsync<ConflictException>();
        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardTasksChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("moved")]
    [InlineData("reordered")]
    [InlineData("move-and-reorder")]
    [InlineData("status-changed")]
    public async Task MissingWorkflowResource_DoesNotPersistOrPublish(string operation)
    {
        var context = new TestContext(operation);
        context.Tasks.Setup(r => r.GetTaskPositionContextAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TaskPositionContext(context.TaskItem, null));
        context.Tasks.Setup(r => r.GetTaskUpdateContextAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TaskUpdateContext(context.TaskItem, false, null, false, true));

        await FluentActions.Awaiting(() => context.Mutate(CancellationToken.None)).Should().ThrowAsync<NotFoundException>();

        context.Tasks.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        context.Tasks.Verify(r => r.MoveToPositionAsync(It.IsAny<TaskItem>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardTasksChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private sealed class TestContext
    {
        public TestKanbanUnitOfWork UnitOfWork { get; } = new();
        public Mock<ITaskRepository> Tasks { get; } = new();
        public Mock<IBoardChangeNotifier> Notifier { get; } = new();
        public Board Board { get; }
        public TaskItem TaskItem { get; }
        public Guid PersistedTaskId { get; private set; }
        public Func<CancellationToken, Task> Mutate { get; }

        public TestContext(string operation)
        {
            var project = new Project("Project", "Description", "owner");
            Board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(Board, project);
            var column = Board.AddColumn("Backlog");
            var status = Board.AddStatus("Open");
            var targetColumn = operation == "reordered" ? column : Board.AddColumn("Target");
            var requestedStatus = operation == "status-changed" ? Board.AddStatus("Done") : status;
            var dueDate = DateTime.UtcNow.Date.AddDays(1);
            TaskItem = new TaskItem(Board.Id, column.Id, status.Id, "Original", 1, dueDate);
            typeof(TaskItem).GetProperty(nameof(TaskItem.Board))!.SetValue(TaskItem, Board);
            PersistedTaskId = TaskItem.Id;
            if (operation is "reactivated" or "deleted") TaskItem.SetActiveState(false);
            var user = Mock.Of<ICurrentUser>(u => u.UserId == "owner");
            Tasks.Setup(r => r.GetBoardForTaskCreateAsync(Board.Id, column.Id, "owner", It.IsAny<CancellationToken>())).ReturnsAsync(Board);
            Tasks.Setup(r => r.GetTaskUpdateContextAsync(Board.Id, TaskItem.Id, "owner", It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskUpdateContext(TaskItem, false, true, false, true));
            Tasks.Setup(r => r.GetTaskPositionContextAsync(Board.Id, TaskItem.Id, "owner", It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskPositionContext(TaskItem, true));
            Tasks.Setup(r => r.GetTaskActiveStateContextAsync(Board.Id, TaskItem.Id, "owner", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskActiveStateContext(TaskItem, false, false));
            Tasks.Setup(r => r.GetTaskForDeletionAsync(Board.Id, TaskItem.Id, "owner", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskDeletionContext(TaskItem, false, false));
            Tasks.Setup(r => r.GetWorkflowStateAsync(TaskItem.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new TaskWorkflowState(TaskItem.Id, TaskItem.Title, project.Id, project.Name,
                    Board.Id, Board.Name, TaskItem.ColumnId, column.Name, TaskItem.StatusId, status.Name,
                    status.Outcome, null, null));
            Mutate = operation switch
            {
                "created" => async ct => { await new CreateTaskHandler(user, Mock.Of<IUserService>(), Tasks.Object, Notifier.Object, Mock.Of<IActivityRecorder>(), UnitOfWork)
                    .HandleAsync(Board.Id, new CreateTaskRequest(column.Id, "New", null, null, 1, status.Id, dueDate), ct); },
                "updated" or "status-changed" => ct => new UpdateTaskHandler(user, Mock.Of<IUserService>(), Tasks.Object, Notifier.Object, Mock.Of<IActivityRecorder>(), UnitOfWork)
                    .HandleAsync(Board.Id, TaskItem.Id, new UpdateTaskRequest(operation == "updated" ? "Updated" : TaskItem.Title, null, null, requestedStatus.Id, dueDate, 1), ct),
                "reactivated" or "deactivated" => ct => new UpdateTaskActiveStateHandler(Tasks.Object, user, Notifier.Object)
                    .HandleAsync(Board.Id, TaskItem.Id, new UpdateTaskActiveStateRequest(operation == "reactivated", 1), ct),
                "deleted" => ct => new DeleteTaskHandler(user, Tasks.Object, Notifier.Object, UnitOfWork, Mock.Of<IActivityRepository>(), Mock.Of<IActivityRecorder>()).HandleAsync(Board.Id, TaskItem.Id, 1, ct),
                "moved" or "reordered" or "move-and-reorder" => ct => new UpdateTaskPositionHandler(user, Tasks.Object, Notifier.Object, Mock.Of<IActivityRecorder>(), UnitOfWork)
                    .HandleAsync(Board.Id, TaskItem.Id, new UpdateTaskPositionRequest(targetColumn.Id, operation == "moved" ? 1 : 2, 1), ct),
                _ => throw new ArgumentException("Unknown operation.")
            };
        }

        public void Persistence(Func<Task> save)
        {
            Tasks.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(save);
            UnitOfWork.Commit = save;
            Tasks.Setup(r => r.AddAtOrderAsync(It.IsAny<TaskItem>(), It.IsAny<CancellationToken>()))
                .Callback<TaskItem, CancellationToken>((task, _) => PersistedTaskId = task.Id)
                .ReturnsAsync((TaskItem task, CancellationToken _) => Board.Statuses.Single(status => status.Id == task.StatusId));
            Tasks.Setup(r => r.DeleteAndCompactAsync(TaskItem, It.IsAny<uint>(), It.IsAny<CancellationToken>())).Returns(save);
            Tasks.Setup(r => r.MoveToPositionAsync(TaskItem, It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>())).Returns(save);
        }
    }
}

