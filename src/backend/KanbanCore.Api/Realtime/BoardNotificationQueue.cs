using System.Runtime.CompilerServices;
using System.Threading.Channels;
using KanbanCore.Application.Features.TaskComments;
using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Api.Realtime;

public sealed class BoardNotificationQueue<TNotification>
    where TNotification : class, IBoardChangeNotification
{
    public const int Capacity = 256;
    private readonly object _gate = new();
    private readonly Dictionary<(Guid BoardId, Guid? TaskId), TNotification?> _pending = new();
    private readonly Channel<(Guid BoardId, Guid? TaskId)> _pendingKeys = Channel.CreateBounded<(Guid BoardId, Guid? TaskId)>(
        new BoundedChannelOptions(Capacity)
        {
            SingleReader = false,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });

    private readonly ILogger<BoardNotificationQueue<TNotification>> _logger;

    public BoardNotificationQueue(ILogger<BoardNotificationQueue<TNotification>> logger)
    {
        _logger = logger;
    }

    public void Enqueue(TNotification notification, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Guid? taskId = null;
        if (notification is TaskCommentsChanged comments)
            taskId = comments.TaskId;

        var key = (notification.BoardId, taskId);
        var accepted = false;
        lock (_gate) {
            if (_pending.ContainsKey(key)) {
                // Comments coalesce per task; other notifications coalesce per board.
                _pending[key] = notification;
                accepted = true;
            } else if (_pending.Count < Capacity) {
                _pending.Add(key, notification);
                accepted = _pendingKeys.Writer.TryWrite(key);
                if (!accepted) _pending.Remove(key);
            }
        }
        // Refresh hints are best-effort; never wait for delivery capacity after a commit.
        if (!accepted)
            _logger.LogWarning("Kanban notification queue full {NotificationType} {BoardId}",
                typeof(TNotification).Name, notification.BoardId);
    }

    public async IAsyncEnumerable<TNotification> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var key in _pendingKeys.Reader.ReadAllAsync(ct)) {
            TNotification notification;
            lock (_gate) {
                notification = _pending[key]!;
                _pending[key] = null;
            }
            yield return notification;
        }
    }

    public void Complete(Guid boardId, Guid? taskId = null)
    {
        var key = (boardId, taskId);
        lock (_gate) {
            if (!_pending.TryGetValue(key, out var next)) 
                return;

            if (next is null) 
                _pending.Remove(key);
            else 
                _pendingKeys.Writer.TryWrite(key);
        }
    }
}
