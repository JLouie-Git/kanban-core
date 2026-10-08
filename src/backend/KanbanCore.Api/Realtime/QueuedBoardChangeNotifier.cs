using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Features.Columns;

namespace KanbanCore.Api.Realtime;

public sealed class QueuedBoardChangeNotifier(
    BoardColumnNotificationQueue queue, SignalRBoardChangeNotifier delivery) : IBoardChangeNotifier
{
    public Task NotifyAsync(BoardColumnsChanged notification, CancellationToken ct = default)
    {
        queue.Enqueue(notification, ct);
        return Task.CompletedTask;
    }

    public Task NotifyAsync(BoardResourceChanged notification, CancellationToken ct = default)
        => delivery.NotifyAsync(notification, ct);
}
