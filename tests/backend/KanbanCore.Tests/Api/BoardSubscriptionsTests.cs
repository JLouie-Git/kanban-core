using System.Security.Claims;
using FluentAssertions;
using KanbanCore.Api.Realtime;

namespace KanbanCore.Tests.Api;

public sealed class BoardSubscriptionsTests
{
    [Fact]
    public async Task GroupCleanup_BlocksASameConnectionJoin_UntilCleanupCompletes()
    {
        var subscriptions = new BoardSubscriptions();
        subscriptions.Register("connection");
        subscriptions.Register("other-connection");
        var cleanupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operations = new List<string>();
        var cleanup = subscriptions.ExecuteAsync("connection", async () =>
        {
            cleanupStarted.SetResult();
            await finishCleanup.Task;
            operations.Add("removed-old-group");
        });
        await cleanupStarted.Task;
        var join = subscriptions.ExecuteAsync("connection", () =>
        {
            operations.Add("joined-new-group");
            return Task.CompletedTask;
        });
        try
        {
            join.IsCompleted.Should().BeFalse();
            var unrelatedJoin = subscriptions.ExecuteAsync("other-connection", () => Task.CompletedTask);
            unrelatedJoin.IsCompletedSuccessfully.Should().BeTrue();
        }
        finally { finishCleanup.TrySetResult(); }
        await Task.WhenAll(cleanup, join);
        operations.Should().Equal("removed-old-group", "joined-new-group");
    }

    [Fact]
    public async Task Disconnect_DropsPendingConnectionOperations_WithoutLeavingASubscription()
    {
        var subscriptions = new BoardSubscriptions();
        const string connectionId = "connection";
        subscriptions.Register(connectionId);
        subscriptions.Set(connectionId, Guid.NewGuid(), new ClaimsPrincipal());
        var finishDisconnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnect = subscriptions.ExecuteAsync(connectionId, async () =>
        {
            await finishDisconnect.Task;
            subscriptions.Remove(connectionId);
        });
        var ran = false;
        var pendingJoin = subscriptions.ExecuteAsync(connectionId, () =>
        {
            ran = true;
            return Task.CompletedTask;
        });
        finishDisconnect.SetResult();
        await Task.WhenAll(disconnect, pendingJoin);
        ran.Should().BeFalse();
        subscriptions.Get(connectionId).Should().BeNull();
    }
}
