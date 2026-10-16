using System.Collections.Concurrent;
using System.Security.Claims;

namespace KanbanCore.Api.Realtime;

// One active board per connection. SignalR itself removes transport groups on disconnect.
public sealed class BoardSubscriptions
{
    private readonly ConcurrentDictionary<string, BoardSubscription> _connections = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _connectionLocks = new();

    public void Register(string connectionId) => _connectionLocks.TryAdd(connectionId, new SemaphoreSlim(1, 1));

    // Hold this gate across group changes and delivery, so a stale publisher cannot affect a newer join.
    public async Task ExecuteAsync(
        string connectionId,
        Func<Task> operation,
        CancellationToken ct = default)
    {
        if (!_connectionLocks.TryGetValue(connectionId, out var gate)) return;
        await gate.WaitAsync(ct);
        try {
            if (_connectionLocks.GetValueOrDefault(connectionId) == gate)
                await operation();
        } finally {
            gate.Release();
        }
    }

    public void Set(string connectionId, Guid boardId, ClaimsPrincipal principal) =>
        _connections[connectionId] = new(connectionId, boardId, principal);

    public BoardSubscription? Get(string connectionId) => _connections.GetValueOrDefault(connectionId);

    public void Remove(string connectionId)
    {
        _connections.TryRemove(connectionId, out _);
        // Pending operations may still hold the semaphore; let GC reclaim it after they finish.
        _connectionLocks.TryRemove(connectionId, out _);
    }

    public void Remove(BoardSubscription subscription) =>
        ((ICollection<KeyValuePair<string, BoardSubscription>>)_connections).Remove(
            new(subscription.ConnectionId, subscription));

    public BoardSubscription[] ForBoard(Guid boardId) =>
        _connections.Values.Where(subscription => subscription.BoardId == boardId).ToArray();
}
