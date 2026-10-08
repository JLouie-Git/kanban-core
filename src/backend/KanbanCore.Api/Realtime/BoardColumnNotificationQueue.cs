using System.Threading.Channels;
using KanbanCore.Application.Features.Columns;

namespace KanbanCore.Api.Realtime;

public sealed class BoardColumnNotificationQueue(ILogger<BoardColumnNotificationQueue> logger)
{
    public const int Capacity = 256;
    private readonly Channel<BoardColumnsChanged> _notifications = Channel.CreateBounded<BoardColumnsChanged>(
        new BoundedChannelOptions(Capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });

    public void Enqueue(BoardColumnsChanged notification, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Refresh hints are best-effort; never wait for delivery capacity after a commit.
        if (!_notifications.Writer.TryWrite(notification))
            logger.LogWarning("Kanban column notification queue full {BoardId}", notification.BoardId);
    }

    public IAsyncEnumerable<BoardColumnsChanged> ReadAllAsync(CancellationToken ct)
        => _notifications.Reader.ReadAllAsync(ct);
}
