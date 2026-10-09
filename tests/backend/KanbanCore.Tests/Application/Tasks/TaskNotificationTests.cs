using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks;
using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Application.Features.Tasks.ActiveState;
using KanbanCore.Application.Features.Tasks.Delete;
using KanbanCore.Application.Features.Tasks.Position;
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
                hint.Should().Be(new BoardTasksChanged(context.Board.ProjectId, context.Board.Id, context.PersistedTaskId, operation));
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
    public async Task InactiveBoard_DoesNotPublish(string operation)
    {
        var context = new TestContext(operation);
        context.Board.Deactivate();
        await FluentActions.Awaiting(() => context.Mutate(CancellationToken.None)).Should().ThrowAsync<ConflictException>();
        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardTasksChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private sealed class TestContext
    {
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
            var dueDate = DateTime.UtcNow.Date.AddDays(1);
            TaskItem = new TaskItem(Board.Id, column.Id, status.Id, "Original", 1, dueDate);
            typeof(TaskItem).GetProperty(nameof(TaskItem.Board))!.SetValue(TaskItem, Board);
            PersistedTaskId = TaskItem.Id;
            if (operation is "reactivated" or "deleted") TaskItem.SetActiveState(false);
            var user = Mock.Of<ICurrentUser>(u => u.UserId == "owner");
            var columns = new Mock<IColumnRepository>();
            columns.Setup(r => r.ColumnExistsForBoardAsync(Board.Id, column.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            var statuses = new Mock<IStatusRepository>();
            Tasks.Setup(r => r.StatusExistsForBoardAsync(Board.Id, status.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            Tasks.Setup(r => r.GetBoardForTaskCreateAsync(Board.Id, column.Id, "owner", It.IsAny<CancellationToken>())).ReturnsAsync(Board);
            Tasks.Setup(r => r.GetTaskForUpdateAsync(Board.Id, TaskItem.Id, "owner", It.IsAny<CancellationToken>())).ReturnsAsync(TaskItem);
            Mutate = operation switch
            {
                "created" => async ct => { await new CreateTaskHandler(user, Mock.Of<IUserService>(), Tasks.Object, Notifier.Object)
                    .HandleAsync(Board.Id, new CreateTaskRequest(column.Id, "New", null, null, 1, status.Id, dueDate), ct); },
                "updated" => ct => new UpdateTaskHandler(user, Mock.Of<IUserService>(), Tasks.Object, columns.Object, statuses.Object, Notifier.Object)
                    .HandleAsync(Board.Id, TaskItem.Id, new UpdateTaskRequest("Updated", null, null, status.Id, dueDate, 1), ct),
                "reactivated" or "deactivated" => ct => new UpdateTaskActiveStateHandler(Tasks.Object, columns.Object, statuses.Object, user, Notifier.Object)
                    .HandleAsync(Board.Id, TaskItem.Id, new UpdateTaskActiveStateRequest(operation == "reactivated", 1), ct),
                "deleted" => ct => new DeleteTaskHandler(user, Tasks.Object, Notifier.Object).HandleAsync(Board.Id, TaskItem.Id, 1, ct),
                "moved" => ct => new UpdateTaskPositionHandler(user, columns.Object, Tasks.Object, Notifier.Object)
                    .HandleAsync(Board.Id, TaskItem.Id, new UpdateTaskPositionRequest(column.Id, 2, 1), ct),
                _ => throw new ArgumentException("Unknown operation.")
            };
        }

        public void Persistence(Func<Task> save)
        {
            Tasks.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(save);
            Tasks.Setup(r => r.AddAtOrderAsync(It.IsAny<TaskItem>(), It.IsAny<CancellationToken>()))
                .Callback<TaskItem, CancellationToken>((task, _) => PersistedTaskId = task.Id).Returns(save);
            Tasks.Setup(r => r.DeleteAndCompactAsync(TaskItem, It.IsAny<uint>(), It.IsAny<CancellationToken>())).Returns(save);
            Tasks.Setup(r => r.MoveToPositionAsync(TaskItem, It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>())).Returns(save);
        }
    }
}

