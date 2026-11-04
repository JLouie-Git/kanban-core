using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Statuses;
using KanbanCore.Application.Features.Statuses.ActiveState;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Statuses.Delete;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Application.Features.Statuses.Reorder;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Statuses;

public sealed class StatusNotificationTests
{
    [Theory]
    [InlineData("created")]
    [InlineData("updated")]
    [InlineData("reordered")]
    [InlineData("deactivated")]
    [InlineData("reactivated")]
    [InlineData("deleted")]
    public async Task SuccessfulMutation_PublishesOnlyAfterPersistence(string operation)
    {
        var context = new TestContext(operation);
        var committed = false;
        context.Persistence(() => { committed = true; return Task.CompletedTask; });
        context.Notifier.Setup(n => n.NotifyAsync(It.IsAny<BoardStatusesChanged>(), CancellationToken.None))
            .Callback<BoardStatusesChanged, CancellationToken>((notification, _) =>
            {
                committed.Should().BeTrue();
                notification.Should().Be(new BoardStatusesChanged(context.Project.Id, context.Board.Id,
                    operation));
            }).Returns(Task.CompletedTask);

        await context.Mutate();

        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardStatusesChanged>(), CancellationToken.None), Times.Once);
    }

    [Theory]
    [InlineData("created")]
    [InlineData("updated")]
    [InlineData("reordered")]
    [InlineData("deactivated")]
    [InlineData("reactivated")]
    [InlineData("deleted")]
    public async Task FailedPersistence_DoesNotPublish(string operation)
    {
        var context = new TestContext(operation);
        context.Persistence(() => Task.FromException(new ConcurrencyException("Concurrent change.")));

        await context.Mutate.Should().ThrowAsync<ConcurrencyException>();

        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardStatusesChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("created", false)]
    [InlineData("updated", false)]
    [InlineData("reordered", false)]
    [InlineData("deactivated", false)]
    [InlineData("reactivated", false)]
    [InlineData("deleted", false)]
    [InlineData("created", true)]
    [InlineData("updated", true)]
    [InlineData("reordered", true)]
    [InlineData("deactivated", true)]
    [InlineData("reactivated", true)]
    [InlineData("deleted", true)]
    public async Task RejectedAccessOrInactiveBoard_DoesNotPublish(string operation, bool inactiveBoard)
    {
        var context = new TestContext(operation);
        if (inactiveBoard) context.Board.Deactivate();
        else
        {
            context.Boards.Setup(r => r.GetOwnedBoardWithStatusesAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Board?)null);
            context.Statuses.Setup(r => r.GetOwnedStatusWithBoardAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Status?)null);
            context.Statuses.Setup(r => r.GetStatusDeletionContextAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((StatusDeletionContext?)null);
            context.Statuses.Setup(r => r.GetStatusUpdateContextAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((StatusUpdateContext?)null);
        }

        await context.Mutate.Should().ThrowAsync<ExpectedApplicationException>();

        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardStatusesChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("created")]
    [InlineData("updated")]
    public async Task InvalidInput_DoesNotPublish(string operation)
    {
        var context = new TestContext(operation, invalidInput: true);
        await context.Mutate.Should().ThrowAsync<ArgumentException>();
        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardStatusesChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task InvalidOrder_DoesNotPublish()
    {
        var context = new TestContext("reordered");
        var handler = new ReorderStatusHandler(context.Statuses.Object,
            Mock.Of<ICurrentUser>(user => user.UserId == "owner"), context.Notifier.Object, Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
        var act = () => handler.HandleAsync(context.Board.Id, context.Status.Id, new ReorderStatusRequest(0, 1), CancellationToken.None);
        await act.Should().ThrowAsync<ArgumentException>();
        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardStatusesChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private sealed class TestContext
    {
        public Mock<IStatusRepository> Statuses { get; } = new();
        public Mock<IBoardRepository> Boards { get; } = new();
        public Mock<IBoardChangeNotifier> Notifier { get; } = new();
        public Project Project { get; } = new("Project", "Description", "owner");
        public Board Board { get; }
        public Status Status { get; }
        public Func<Task> Mutate { get; }

        public TestContext(string operation, bool invalidInput = false)
        {
            Board = new Board(Project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(Board, Project);
            Status = Board.AddStatus("Backlog");
            typeof(Status).GetProperty(nameof(Status.Board))!.SetValue(Status, Board);
            if (operation is "reactivated" or "deleted") Status.SetActiveState(false);
            var user = Mock.Of<ICurrentUser>(u => u.UserId == "owner");
            Boards.Setup(r => r.GetOwnedBoardWithStatusesAsync(Board.Id, "owner", It.IsAny<CancellationToken>())).ReturnsAsync(Board);
            Statuses.Setup(r => r.GetOwnedStatusWithBoardAsync(Status.Id, "owner", It.IsAny<CancellationToken>())).ReturnsAsync(Status);
            Statuses.Setup(r => r.GetStatusDeletionContextAsync(Status.Id, "owner", It.IsAny<CancellationToken>())).ReturnsAsync(new StatusDeletionContext(Status, false));
            Statuses.Setup(r => r.GetStatusUpdateContextAsync(Status.Id, "owner", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new StatusUpdateContext(Status, false));
            Notifier.Setup(n => n.NotifyAsync(It.IsAny<BoardStatusesChanged>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            Mutate = operation switch
            {
                "created" => async () => { await new CreateStatusHandler(Boards.Object, Statuses.Object, user, Notifier.Object, Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork())
                    .HandleAsync(Board.Id, new CreateStatusRequest(invalidInput ? "" : "Ready"), CancellationToken.None); },
                "updated" => () => new UpdateStatusHandler(Statuses.Object, user, Notifier.Object, Mock.Of<ITaskRepository>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork())
                    .HandleAsync(Board.Id, Status.Id, new UpdateStatusRequest(invalidInput ? "" : "Ready", 1), CancellationToken.None),
                "reordered" => () => new ReorderStatusHandler(Statuses.Object, user, Notifier.Object, Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork())
                    .HandleAsync(Board.Id, Status.Id, new ReorderStatusRequest(2, 1), CancellationToken.None),
                "deactivated" or "reactivated" => () => new UpdateStatusActiveStateHandler(Statuses.Object, user, Notifier.Object, Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork())
                    .HandleAsync(Board.Id, Status.Id, new UpdateStatusActiveStateRequest(operation == "reactivated", 1), CancellationToken.None),
                "deleted" => () => new DeleteStatusHandler(Statuses.Object, user, Notifier.Object, Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork())
                    .HandleAsync(Board.Id, Status.Id, 1, CancellationToken.None),
                _ => throw new ArgumentException("Unknown operation.")
            };
        }

        public void Persistence(Func<Task> save)
        {
            Statuses.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(save);
            Statuses.Setup(r => r.ReorderAsync(Status, It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>())).Returns(async () => { await save(); return new StatusReorderResult(1, 2, [], []); });
        }
    }
}
