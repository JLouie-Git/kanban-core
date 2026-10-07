using System.Collections.Concurrent;
using System.Security.Claims;

namespace KanbanCore.Api.Realtime;

// One active board per connection. SignalR itself removes transport groups on disconnect.
public sealed class BoardSubscriptions
{
    private readonly ConcurrentDictionary<string, BoardSubscription> _connections = new();

    public void Set(string connectionId, Guid boardId, ClaimsPrincipal principal) =>
        _connections[connectionId] = new(connectionId, boardId, principal);

    public BoardSubscription? Get(string connectionId) => _connections.GetValueOrDefault(connectionId);

    public void Remove(string connectionId) => _connections.TryRemove(connectionId, out _);

    public void Remove(BoardSubscription subscription) =>
        ((ICollection<KeyValuePair<string, BoardSubscription>>)_connections).Remove(
            new(subscription.ConnectionId, subscription));

    public BoardSubscription[] ForBoard(Guid boardId) =>
        _connections.Values.Where(subscription => subscription.BoardId == boardId).ToArray();
}
