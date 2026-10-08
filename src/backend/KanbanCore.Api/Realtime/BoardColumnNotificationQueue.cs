using System.Threading.Channels;
using KanbanCore.Application.Features.Columns;

namespace KanbanCore.Api.Realtime;

public sealed class BoardColumnNotificationQueue(ILogger<BoardColumnNotificationQueue> logger)
{
    public const int Capacity = 256;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, BoardColumnsChanged?> _pending = new();
    private readonly Channel<Guid> _boards = Channel.CreateBounded<Guid>(
        new BoundedChannelOptions(Capacity)
        {
            SingleReader = false,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });

    public void Enqueue(BoardColumnsChanged notification, CancellationToken ct)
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
            logger.LogWarning("Kanban column notification queue full {BoardId}", notification.BoardId);
    }

    public async IAsyncEnumerable<BoardColumnsChanged> ReadAllAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var boardId in _boards.Reader.ReadAllAsync(ct)) {
            BoardColumnsChanged notification;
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
