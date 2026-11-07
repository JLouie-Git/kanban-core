using KanbanCore.Tests.Common;
using KanbanCore.Application.Features.Boards.Common;
using System.Security.Claims;
using FluentAssertions;
using KanbanCore.Api.Auth;
using KanbanCore.Api.Realtime;
using KanbanCore.Api.HostedServices;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Features.Columns;
using KanbanCore.Application.Features.Statuses;
using KanbanCore.Application.Features.Tasks;
using KanbanCore.Application.Features.TaskComments;
using KanbanCore.Application.Features.Columns.Update;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace KanbanCore.Tests.Api;

public sealed class SignalRBoardChangeNotifierTests
{
    [Fact]
    public Task CommentHint_TargetsOnlyAuthorizedBoardSubscribers_WithMetadataOnly()
        => AssertNotificationScopeAsync(boardId => new TaskCommentsChanged(Guid.NewGuid(), boardId, Guid.NewGuid(), "updated"),
            KanbanHub.CommentsChangedEvent, notifier => notifier);

    [Fact]
    public async Task CommentQueue_PreservesHintsForDifferentTasksOnSameBoard()
    {
        var queue = new BoardNotificationQueue<TaskCommentsChanged>(NullLogger<BoardNotificationQueue<TaskCommentsChanged>>.Instance);
        var first = new TaskCommentsChanged(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "created");
        var second = first with { TaskId = Guid.NewGuid() };
        queue.Enqueue(first, CancellationToken.None);
        queue.Enqueue(second, CancellationToken.None);
        queue.Enqueue(first with { Reason = "updated" }, CancellationToken.None);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var reader = queue.ReadAllAsync(timeout.Token).GetAsyncEnumerator();
        (await reader.MoveNextAsync()).Should().BeTrue();
        reader.Current.Should().Be(first with { Reason = "updated" });
        queue.Complete(first.BoardId, first.TaskId);
        (await reader.MoveNextAsync()).Should().BeTrue();
        reader.Current.Should().Be(second);
        queue.Complete(second.BoardId, second.TaskId);
        queue.Enqueue(first, CancellationToken.None);
        (await reader.MoveNextAsync()).Should().BeTrue();
        reader.Current.Should().Be(first);
        queue.Complete(first.BoardId, first.TaskId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TaskHints_IsolateSlowBoards_AndCoalescePendingChanges(bool failFirstDelivery)
        => AssertBoardIsolationAsync((boardId, reason) => new BoardTasksChanged(Guid.NewGuid(), boardId, Guid.NewGuid(), reason),
            KanbanHub.TasksChangedEvent, failFirstDelivery, notifier => notifier);

    [Fact]
    public Task TaskHint_TargetsOnlyAuthorizedBoardSubscribers_WithMetadataOnly()
        => AssertNotificationScopeAsync(boardId => new BoardTasksChanged(Guid.NewGuid(), boardId, Guid.NewGuid(), "updated"),
            KanbanHub.TasksChangedEvent, notifier => notifier);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task SlowBoard_DoesNotDelayOtherBoards_AndCoalescesItsPendingHints(bool statusChanges, bool failFirstDelivery)
        => statusChanges
            ? AssertBoardIsolationAsync((boardId, reason) => new BoardStatusesChanged(Guid.NewGuid(), boardId, reason),
                KanbanHub.StatusesChangedEvent, failFirstDelivery, notifier => notifier)
            : AssertBoardIsolationAsync((boardId, reason) => new BoardColumnsChanged(Guid.NewGuid(), boardId, reason),
                KanbanHub.ColumnsChangedEvent, failFirstDelivery, notifier => notifier);

    private static async Task AssertBoardIsolationAsync<TNotification>(
        Func<Guid, string, TNotification> createNotification, string eventName, bool failFirstDelivery,
        Func<SignalRBoardChangeNotifier, IBoardNotificationDelivery<TNotification>> getDelivery)
        where TNotification : class, IBoardChangeNotification
    {
        using var context = new TestContext(1);
        var otherBoard = Guid.NewGuid();
        var principal = context.Subscriptions.ForBoard(context.BoardId)[0].Principal;
        context.Subscriptions.Register("healthy-board");
        context.Subscriptions.Set("healthy-board", otherBoard, principal);
        context.Access.Setup(a => a.EnsureCanReadBoardAsync(otherBoard, "member", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var latestDelivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var healthyDelivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowCalls = 0;
        var latest = createNotification(context.BoardId, "updated");
        var slow = new Mock<ISingleClientProxy>();
        slow.Setup(p => p.SendCoreAsync(eventName, It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, object[] arguments, CancellationToken ct) => {
                if (Interlocked.Increment(ref slowCalls) == 1) {
                    firstStarted.TrySetResult();
                    await releaseFirst.Task.WaitAsync(ct);
                    if (failFirstDelivery) throw new InvalidOperationException("Transport failed.");
                } else {
                    arguments.Should().Equal(latest);
                    latestDelivered.TrySetResult();
                }
            });
        var healthy = new Mock<ISingleClientProxy>();
        healthy.Setup(p => p.SendCoreAsync(eventName, It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback(() => healthyDelivered.TrySetResult()).Returns(Task.CompletedTask);
        context.Clients.Setup(c => c.Client("connection-0")).Returns(slow.Object);
        context.Clients.Setup(c => c.Client("healthy-board")).Returns(healthy.Object);
        var queue = new BoardNotificationQueue<TNotification>(NullLogger<BoardNotificationQueue<TNotification>>.Instance);
        await using var services = new ServiceCollection()
            .AddScoped<IBoardNotificationDelivery<TNotification>>(_ => getDelivery(context.CreateNotifier()))
            .BuildServiceProvider();
        using var worker = new BoardNotificationHostedService<TNotification>(queue,
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<BoardNotificationHostedService<TNotification>>.Instance);
        await worker.StartAsync(CancellationToken.None);
        try {
            queue.Enqueue(createNotification(context.BoardId, "created"), CancellationToken.None);
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            for (var index = 0; index < BoardNotificationQueue<TNotification>.Capacity * 2; index++)
                queue.Enqueue(createNotification(context.BoardId, "updated"), CancellationToken.None);
            queue.Enqueue(latest, CancellationToken.None);
            queue.Enqueue(createNotification(otherBoard, "created"), CancellationToken.None);
            await healthyDelivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            slowCalls.Should().Be(1, "the same board must not publish concurrently");
            releaseFirst.TrySetResult();
            await latestDelivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        } finally {
            releaseFirst.TrySetResult();
            await worker.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        }
        slowCalls.Should().Be(2, "repeated mutations retain only one pending hint for this board");
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 12)]
    [InlineData(true, 1)]
    [InlineData(true, 12)]
    public async Task QueuedMutation_CompletesWhileBackgroundRecipientsAreBlocked(bool statusChanges, int recipientCount)
    {
        var project = new Project("Project", "Description", "owner");
        var board = new Board(project.Id, "Board");
        typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
        using var context = new TestContext(recipientCount, board.Id);
        var sendStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proxy = new Mock<ISingleClientProxy>();
        var eventName = statusChanges ? KanbanHub.StatusesChangedEvent : KanbanHub.ColumnsChangedEvent;
        proxy.Setup(p => p.SendCoreAsync(eventName, It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, object[] _, CancellationToken ct) => {
                sendStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            });
        context.Clients.Setup(c => c.Client(It.IsAny<string>())).Returns(proxy.Object);
        var columnQueue = new BoardNotificationQueue<BoardColumnsChanged>(NullLogger<BoardNotificationQueue<BoardColumnsChanged>>.Instance);
        var statusQueue = new BoardNotificationQueue<BoardStatusesChanged>(NullLogger<BoardNotificationQueue<BoardStatusesChanged>>.Instance);
        await using var services = new ServiceCollection()
            .AddScoped<IBoardNotificationDelivery<BoardColumnsChanged>>(_ => context.Notifier)
            .AddScoped<IBoardNotificationDelivery<BoardStatusesChanged>>(_ => context.Notifier).BuildServiceProvider();
        using Microsoft.Extensions.Hosting.BackgroundService worker = statusChanges
            ? new BoardNotificationHostedService<BoardStatusesChanged>(statusQueue,
                services.GetRequiredService<IServiceScopeFactory>(), NullLogger<BoardNotificationHostedService<BoardStatusesChanged>>.Instance)
            : new BoardNotificationHostedService<BoardColumnsChanged>(columnQueue,
                services.GetRequiredService<IServiceScopeFactory>(), NullLogger<BoardNotificationHostedService<BoardColumnsChanged>>.Instance);
        await worker.StartAsync(CancellationToken.None);
        var taskQueue = new BoardNotificationQueue<BoardTasksChanged>(NullLogger<BoardNotificationQueue<BoardTasksChanged>>.Instance);
        var notifier = new QueuedBoardChangeNotifier(new BoardNotificationQueue<TaskCommentsChanged>(NullLogger<BoardNotificationQueue<TaskCommentsChanged>>.Instance), taskQueue, columnQueue, statusQueue, context.Notifier);
        var user = Mock.Of<ICurrentUser>(u => u.UserId == "owner");
        var committed = false;
        Func<Task> mutate;
        if (statusChanges) {
            var status = board.AddStatus("Backlog");
            typeof(Status).GetProperty(nameof(Status.Board))!.SetValue(status, board);
            var repository = new Mock<IStatusRepository>();
            repository.Setup(r => r.GetStatusUpdateContextAsync(status.Id, "owner", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new StatusUpdateContext(status, false));
            repository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Callback(() => committed = true).Returns(Task.CompletedTask);
            var handler = new UpdateStatusHandler(repository.Object, user, notifier, Mock.Of<ITaskRepository>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            mutate = () => handler.HandleAsync(board.Id, status.Id, new UpdateStatusRequest("Ready", 1), CancellationToken.None);
        } else {
            var column = board.AddColumn("Backlog");
            typeof(Column).GetProperty(nameof(Column.Board))!.SetValue(column, board);
            var repository = new Mock<IColumnRepository>();
            repository.Setup(r => r.GetColumnUpdateContextAsync(column.Id, "owner", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ColumnUpdateContext(column, false));
            repository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Callback(() => committed = true).Returns(Task.CompletedTask);
            var handler = new UpdateColumnHandler(repository.Object, user, notifier, Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            mutate = () => handler.HandleAsync(board.Id, column.Id, new UpdateColumnRequest("Ready", 1), CancellationToken.None);
        }
        try {
            await mutate().WaitAsync(TimeSpan.FromSeconds(5));
            await sendStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            committed.Should().BeTrue();
        } finally {
            await worker.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FullQueue_DropsAndLogsWithoutWaiting_AndPreservesAcceptedOrder(bool statusChanges)
        => statusChanges
            ? AssertQueueCapacityAsync(boardId => new BoardStatusesChanged(Guid.NewGuid(), boardId, "updated"))
            : AssertQueueCapacityAsync(boardId => new BoardColumnsChanged(Guid.NewGuid(), boardId, "updated"));

    private static async Task AssertQueueCapacityAsync<TNotification>(Func<Guid, TNotification> createNotification)
        where TNotification : class, IBoardChangeNotification
    {
        var logger = new Mock<ILogger<BoardNotificationQueue<TNotification>>>();
        var queue = new BoardNotificationQueue<TNotification>(logger.Object);
        var accepted = Enumerable.Range(0, BoardNotificationQueue<TNotification>.Capacity)
            .Select(_ => createNotification(Guid.NewGuid())).ToArray();
        foreach (var notification in accepted) queue.Enqueue(notification, CancellationToken.None);
        queue.Enqueue(createNotification(Guid.NewGuid()), CancellationToken.None);
        logger.Verify(l => l.Log(LogLevel.Warning, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var reader = queue.ReadAllAsync(timeout.Token).GetAsyncEnumerator();
        foreach (var expected in accepted) {
            (await reader.MoveNextAsync()).Should().BeTrue();
            reader.Current.Should().Be(expected);
            queue.Complete(expected.BoardId);
        }
    }

    [Fact]
    public async Task DifferentNotificationTypes_RetainIndependentHintsForTheSameBoard()
    {
        using var context = new TestContext(0);
        var columnQueue = new BoardNotificationQueue<BoardColumnsChanged>(NullLogger<BoardNotificationQueue<BoardColumnsChanged>>.Instance);
        var statusQueue = new BoardNotificationQueue<BoardStatusesChanged>(NullLogger<BoardNotificationQueue<BoardStatusesChanged>>.Instance);
        var taskQueue = new BoardNotificationQueue<BoardTasksChanged>(NullLogger<BoardNotificationQueue<BoardTasksChanged>>.Instance);
        var notifier = new QueuedBoardChangeNotifier(new BoardNotificationQueue<TaskCommentsChanged>(NullLogger<BoardNotificationQueue<TaskCommentsChanged>>.Instance), taskQueue, columnQueue, statusQueue, context.Notifier);
        var column = new BoardColumnsChanged(Guid.NewGuid(), context.BoardId, "updated");
        var status = new BoardStatusesChanged(column.ProjectId, context.BoardId, "updated");
        var task = new BoardTasksChanged(column.ProjectId, context.BoardId, Guid.NewGuid(), "created");
        await notifier.NotifyAsync(task);
        await notifier.NotifyAsync(column);
        await notifier.NotifyAsync(status);
        var latestColumn = column with { Reason = "reordered" };
        var latestStatus = status with { Reason = "deactivated" };
        var latestTask = task with { TaskId = Guid.NewGuid(), Reason = "updated" };
        await notifier.NotifyAsync(latestTask);
        await notifier.NotifyAsync(latestColumn);
        await notifier.NotifyAsync(latestStatus);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var tasks = taskQueue.ReadAllAsync(timeout.Token).GetAsyncEnumerator();
        (await tasks.MoveNextAsync()).Should().BeTrue();
        tasks.Current.Should().Be(latestTask);
        taskQueue.Complete(context.BoardId);
        await using var columns = columnQueue.ReadAllAsync(timeout.Token).GetAsyncEnumerator();
        await using var statuses = statusQueue.ReadAllAsync(timeout.Token).GetAsyncEnumerator();
        (await columns.MoveNextAsync()).Should().BeTrue();
        (await statuses.MoveNextAsync()).Should().BeTrue();
        columns.Current.Should().Be(latestColumn);
        statuses.Current.Should().Be(latestStatus);
        columnQueue.Complete(context.BoardId);
        statusQueue.Complete(context.BoardId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ConfigurationNotification_TargetsOnlyAuthorizedBoardSubscribers_WithMetadataOnly(bool statusChanges)
        => statusChanges
            ? AssertNotificationScopeAsync(boardId => new BoardStatusesChanged(Guid.NewGuid(), boardId, "updated"), KanbanHub.StatusesChangedEvent, notifier => notifier)
            : AssertNotificationScopeAsync(boardId => new BoardColumnsChanged(Guid.NewGuid(), boardId, "updated"), KanbanHub.ColumnsChangedEvent, notifier => notifier);

    private static async Task AssertNotificationScopeAsync<TNotification>(Func<Guid, TNotification> createNotification, string eventName,
        Func<SignalRBoardChangeNotifier, IBoardNotificationDelivery<TNotification>> getDelivery)
        where TNotification : class, IBoardChangeNotification
    {
        using var context = new TestContext(2);
        var proxy = new Mock<ISingleClientProxy>();
        var notification = createNotification(context.BoardId);
        proxy.Setup(p => p.SendCoreAsync(eventName, It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback<string, object[], CancellationToken>((_, payload, _) => payload.Should().Equal(notification))
            .Returns(Task.CompletedTask);
        context.Clients.Setup(c => c.Client(It.IsAny<string>())).Returns(proxy.Object);
        var principal = context.Subscriptions.ForBoard(context.BoardId)[0].Principal;
        context.Subscriptions.Register("other-board");
        context.Subscriptions.Set("other-board", Guid.NewGuid(), principal);

        await getDelivery(context.Notifier).NotifyAsync(notification);

        proxy.Verify(p => p.SendCoreAsync(eventName, It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        context.Clients.Verify(c => c.Client("other-board"), Times.Never);
        typeof(TNotification).GetProperties().Select(p => p.Name).Should().BeEquivalentTo(
            typeof(TNotification) == typeof(BoardTasksChanged) || typeof(TNotification) == typeof(TaskCommentsChanged)
                ? new[] { "ProjectId", "BoardId", "TaskId", "Reason" }
                : new[] { "ProjectId", "BoardId", "Reason" });
    }

    [Fact]
    public async Task ColumnTransportFailure_IsLogged_AndCommittedHandlerStillSucceeds()
    {
        using var context = new TestContext(1);
        var project = new Project("Project", "Description", "owner");
        var board = new Board(project.Id, "Board");
        // Route this mutation to the subscribed board.
        typeof(Board).GetProperty(nameof(Board.Id))!.SetValue(board, context.BoardId);
        typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
        var column = board.AddColumn("Backlog");
        typeof(Column).GetProperty(nameof(Column.Board))!.SetValue(column, board);
        var committed = false;
        var repository = new Mock<IColumnRepository>();
        repository.Setup(r => r.GetColumnUpdateContextAsync(column.Id, "owner", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ColumnUpdateContext(column, false));
        repository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).Callback(() => committed = true).Returns(Task.CompletedTask);
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(p => p.SendCoreAsync(KanbanHub.ColumnsChangedEvent, It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback(() => committed.Should().BeTrue()).ThrowsAsync(new InvalidOperationException("Transport unavailable."));
        context.Clients.Setup(c => c.Client(It.IsAny<string>())).Returns(proxy.Object);
        var handler = new UpdateColumnHandler(repository.Object, Mock.Of<ICurrentUser>(u => u.UserId == "owner"), context.Notifier, Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());

        await handler.HandleAsync(board.Id, column.Id, new UpdateColumnRequest("Ready", 1), CancellationToken.None);

        committed.Should().BeTrue();
        column.Name.Should().Be("Ready");
        context.Logger.Verify(l => l.Log(LogLevel.Error, It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("Kanban notification recipient failed")),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Fact]
    public async Task BlockedRecipient_DoesNotDelayAHealthyRecipient()
    {
        using var context = new TestContext(2);
        var blockedConnection = context.Subscriptions.ForBoard(context.BoardId)[0].ConnectionId;
        var releaseBlockedSend = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var healthyReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocked = new Mock<ISingleClientProxy>();
        var healthy = new Mock<ISingleClientProxy>();
        blocked.Setup(client => client.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Returns(releaseBlockedSend.Task);
        healthy.Setup(client => client.SendCoreAsync(KanbanHub.ChangedEvent, It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback(() => healthyReceived.TrySetResult()).Returns(Task.CompletedTask);
        context.Clients.Setup(clients => clients.Client(It.IsAny<string>())).Returns(healthy.Object);
        context.Clients.Setup(clients => clients.Client(blockedConnection)).Returns(blocked.Object);

        var publishing = context.Notifier.NotifyAsync(context.Notification);
        try
        {
            await healthyReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            publishing.IsCompleted.Should().BeFalse("the blocked client still has an outstanding send");
        }
        finally { releaseBlockedSend.TrySetResult(); }
        await publishing;
    }

    [Fact]
    public async Task RecipientTimeout_ReleasesSaturatedDeliverySlots_ForAHealthyRecipient()
    {
        using var context = new TestContext(11);
        // The final recipient must queue behind ten blocked sends.
        var healthyConnection = context.Subscriptions.ForBoard(context.BoardId)[^1].ConnectionId;
        var healthyReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockedSendsCancelled = 0;
        var blocked = new Mock<ISingleClientProxy>();
        var healthy = new Mock<ISingleClientProxy>();
        async Task BlockUntilDeadlineAsync(string method, object[] arguments, CancellationToken ct)
        {
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref blockedSendsCancelled);
                throw;
            }
        }
        blocked.Setup(client => client.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Returns(BlockUntilDeadlineAsync);
        healthy.Setup(client => client.SendCoreAsync(KanbanHub.ChangedEvent, It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback(() => healthyReceived.TrySetResult()).Returns(Task.CompletedTask);
        context.Clients.Setup(clients => clients.Client(It.IsAny<string>())).Returns(blocked.Object);
        context.Clients.Setup(clients => clients.Client(healthyConnection)).Returns(healthy.Object);
        using var cleanup = new CancellationTokenSource();
        var publishing = context.Notifier.NotifyAsync(context.Notification, cleanup.Token);
        try
        {
            await healthyReceived.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await publishing.WaitAsync(TimeSpan.FromSeconds(5));
            cleanup.IsCancellationRequested.Should().BeFalse("recipient timeouts must not cancel the caller");
            blockedSendsCancelled.Should().Be(10);
            foreach (var subscription in context.Subscriptions.ForBoard(context.BoardId))
            {
                var nextOperation = context.Subscriptions.ExecuteAsync(subscription.ConnectionId, () => Task.CompletedTask);
                nextOperation.IsCompletedSuccessfully.Should().BeTrue();
            }
        }
        finally
        {
            cleanup.Cancel();
            try { await publishing; }
            catch (OperationCanceledException) when (cleanup.IsCancellationRequested) { }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AuthorizationChecks_AreSerializedAcrossRecipientsAndPublications(bool concurrentPublications)
    {
        using var context = new TestContext(concurrentPublications ? 1 : 2);
        var firstCheckStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseChecks = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var activeChecks = 0;
        var overlapObserved = 0;
        async Task CheckBoardAccessAsync(Guid boardId, string userId, string message, CancellationToken ct)
        {
            if (Interlocked.Increment(ref activeChecks) > 1)
                Interlocked.Exchange(ref overlapObserved, 1);
            firstCheckStarted.TrySetResult();
            try { await releaseChecks.Task.WaitAsync(ct); }
            finally { Interlocked.Decrement(ref activeChecks); }
        }
        context.Access.Setup(access => access.EnsureCanReadBoardAsync(context.BoardId,
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(CheckBoardAccessAsync);
        var client = new Mock<ISingleClientProxy>();
        client.Setup(proxy => proxy.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        context.Clients.Setup(clients => clients.Client(It.IsAny<string>())).Returns(client.Object);
        var publishing = context.Notifier.NotifyAsync(context.Notification);
        var secondPublishing = concurrentPublications
            ? context.Notifier.NotifyAsync(context.Notification with { EventId = Guid.NewGuid() })
            : Task.CompletedTask;
        try
        {
            await firstCheckStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            context.Access.Verify(access => access.EnsureCanReadBoardAsync(context.BoardId,
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            releaseChecks.TrySetResult();
            await Task.WhenAll(publishing, secondPublishing).WaitAsync(TimeSpan.FromSeconds(5));
        }
        overlapObserved.Should().Be(0);
        client.Verify(proxy => proxy.SendCoreAsync(KanbanHub.ChangedEvent,
            It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AccessRevokedWhileQueued_PreventsDeliveryAndRemovesSubscription(bool deactivateAccount)
    {
        using var context = new TestContext(11);
        var queuedConnection = context.Subscriptions.ForBoard(context.BoardId)[^1].ConnectionId;
        var releaseBlockedSends = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocked = new Mock<ISingleClientProxy>();
        var queued = new Mock<ISingleClientProxy>();
        blocked.Setup(client => client.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Returns(releaseBlockedSends.Task);
        queued.Setup(client => client.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        context.Clients.Setup(clients => clients.Client(It.IsAny<string>())).Returns(blocked.Object);
        context.Clients.Setup(clients => clients.Client(queuedConnection)).Returns(queued.Object);

        var publishing = context.Notifier.NotifyAsync(context.Notification);
        try
        {
            if (deactivateAccount) context.User.Deactivate();
            else context.Access.Setup(access => access.EnsureCanReadBoardAsync(context.BoardId,
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new NotFoundException("Board subscription unavailable."));
        }
        finally { releaseBlockedSends.TrySetResult(); }
        await publishing.WaitAsync(TimeSpan.FromSeconds(5));

        queued.Verify(client => client.SendCoreAsync(KanbanHub.ChangedEvent,
            It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Never);
        queued.Verify(client => client.SendCoreAsync(KanbanHub.SubscriptionRevokedEvent,
            It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Once);
        context.Subscriptions.Get(queuedConnection).Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedDeliveryOrRevocationNotice_DoesNotSkipAHealthyRecipient(bool accessRevoked)
    {
        using var context = new TestContext(2);
        var failedConnection = context.Subscriptions.ForBoard(context.BoardId)[0].ConnectionId;
        if (accessRevoked)
        {
            context.Access.SetupSequence(access => access.EnsureCanReadBoardAsync(
                    context.BoardId, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new NotFoundException("Board subscription unavailable."))
                .Returns(Task.CompletedTask);
        }
        var failed = new Mock<ISingleClientProxy>();
        var healthy = new Mock<ISingleClientProxy>();
        failed.Setup(client => client.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Transport failed."));
        healthy.Setup(client => client.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        context.Clients.Setup(clients => clients.Client(It.IsAny<string>())).Returns(healthy.Object);
        context.Clients.Setup(clients => clients.Client(failedConnection)).Returns(failed.Object);

        await context.Notifier.NotifyAsync(context.Notification);

        healthy.Verify(client => client.SendCoreAsync(KanbanHub.ChangedEvent,
            It.Is<object[]>(arguments => arguments.Length == 1 && context.Notification.Equals(arguments[0])),
            It.IsAny<CancellationToken>()), Times.Once);
        if (accessRevoked) context.Subscriptions.Get(failedConnection).Should().BeNull();
    }

    [Fact]
    public async Task CallerCancellation_DrainsActiveAndQueuedDeliveries_AndReleasesConnectionGates()
    {
        using var context = new TestContext(12);
        var sendsStarted = 0;
        var client = new Mock<ISingleClientProxy>();
        async Task BlockUntilCancelledAsync(string method, object[] arguments, CancellationToken ct)
        {
            Interlocked.Increment(ref sendsStarted);
            await Task.Delay(Timeout.Infinite, ct);
        }
        client.Setup(proxy => proxy.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Returns(BlockUntilCancelledAsync);
        context.Clients.Setup(clients => clients.Client(It.IsAny<string>())).Returns(client.Object);
        using var cancellation = new CancellationTokenSource();
        var publishing = context.Notifier.NotifyAsync(context.Notification, cancellation.Token);
        sendsStarted.Should().BeGreaterThan(0).And.BeLessThan(12);

        cancellation.Cancel();
        await FluentActions.Awaiting(() => publishing.WaitAsync(TimeSpan.FromSeconds(5)))
            .Should().ThrowAsync<OperationCanceledException>();
        foreach (var subscription in context.Subscriptions.ForBoard(context.BoardId))
        {
            var nextOperation = context.Subscriptions.ExecuteAsync(subscription.ConnectionId, () => Task.CompletedTask);
            nextOperation.IsCompletedSuccessfully.Should().BeTrue();
        }
    }

    private sealed class TestContext : IDisposable
    {
        public Guid BoardId { get; } = Guid.NewGuid();
        public BoardSubscriptions Subscriptions { get; } = new();
        public Mock<IHubClients> Clients { get; } = new();
        public Mock<IBoardReadAccessService> Access { get; } = new();
        public Mock<ILogger<SignalRBoardChangeNotifier>> Logger { get; } = new();
        public SignalRBoardChangeNotifier Notifier { get; }
        public Func<SignalRBoardChangeNotifier> CreateNotifier { get; }
        public BoardResourceChanged Notification { get; }
        public ApplicationUser User { get; }

        public TestContext(int connectionCount, Guid? boardId = null)
        {
            if (boardId.HasValue) BoardId = boardId.Value;
            var user = new ApplicationUser { Id = "member", SecurityStamp = "current-stamp" };
            User = user;
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, user.Id),
                 new Claim(AccessTokenCredentialVersion.ClaimType, AccessTokenCredentialVersion.Create(user.Id, user.SecurityStamp))], "Bearer"));
            for (var index = 0; index < connectionCount; index++)
            {
                var connectionId = $"connection-{index}";
                Subscriptions.Register(connectionId);
                Subscriptions.Set(connectionId, BoardId, principal);
            }
            var users = new Mock<UserManager<ApplicationUser>>(new Mock<IUserStore<ApplicationUser>>().Object,
                null!, null!, Array.Empty<IUserValidator<ApplicationUser>>(), Array.Empty<IPasswordValidator<ApplicationUser>>(),
                null!, null!, null!, null!);
            users.Setup(manager => manager.FindByIdAsync(user.Id)).ReturnsAsync(user);
            Access.Setup(access => access.EnsureCanReadBoardAsync(BoardId,
                user.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            var groups = new Mock<IGroupManager>();
            groups.Setup(manager => manager.RemoveFromGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            var hub = new Mock<IHubContext<KanbanHub>>();
            hub.SetupGet(context => context.Clients).Returns(Clients.Object);
            hub.SetupGet(context => context.Groups).Returns(groups.Object);
            CreateNotifier = () => new SignalRBoardChangeNotifier(hub.Object, Subscriptions, Access.Object,
                new ActiveUserTokenValidator(users.Object), Logger.Object);
            Notifier = CreateNotifier();
            Notification = new BoardResourceChanged(Guid.NewGuid(), BoardId, "task", Guid.NewGuid(), "updated", DateTimeOffset.UtcNow);
        }

        public void Dispose()
        {
            Notifier.Dispose();
        }
    }
}
