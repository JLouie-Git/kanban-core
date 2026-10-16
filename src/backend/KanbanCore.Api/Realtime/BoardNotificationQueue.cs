using System.Runtime.CompilerServices;
using System.Threading.Channels;
using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Api.Realtime;

public sealed class BoardNotificationQueue<TNotification>(ILogger<BoardNotificationQueue<TNotification>> logger)
    where TNotification : class, IBoardChangeNotification
{
    public const int Capacity = 256;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, TNotification?> _pending = new();
    private readonly Channel<Guid> _boards = Channel.CreateBounded<Guid>(
        new BoundedChannelOptions(Capacity)
        {
            SingleReader = false,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });

    public void Enqueue(TNotification notification, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var accepted = false;
        lock (_gate) {
            if (_pending.ContainsKey(notification.BoardId)) {
                // An active or scheduled board retains only its latest refresh hint.
                _pending[notification.BoardId] = notification;
                accepted = true;
            } else if (_pending.Count < Capacity) {
                _pending.Add(notification.BoardId, notification);
                accepted = _boards.Writer.TryWrite(notification.BoardId);
                if (!accepted) _pending.Remove(notification.BoardId);
            }
        }
        // Refresh hints are best-effort; never wait for delivery capacity after a commit.
        if (!accepted)
            logger.LogWarning("Kanban notification queue full {NotificationType} {BoardId}",
                typeof(TNotification).Name, notification.BoardId);
    }

    public async IAsyncEnumerable<TNotification> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var boardId in _boards.Reader.ReadAllAsync(ct)) {
            TNotification notification;
            lock (_gate) {
                notification = _pending[boardId]!;
                _pending[boardId] = null;
            }
            yield return notification;
        }
    }

    public void Complete(Guid boardId)
    {
        lock (_gate) {
            if (!_pending.TryGetValue(boardId, out var next)) return;
            if (next is null) _pending.Remove(boardId);
            else _boards.Writer.TryWrite(boardId);
        }
    }
}
