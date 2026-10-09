using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Features.Columns;
using KanbanCore.Application.Features.Statuses;
using KanbanCore.Application.Features.Tasks;

namespace KanbanCore.Api.Realtime;

public sealed class QueuedBoardChangeNotifier(
    BoardNotificationQueue<BoardTasksChanged> taskQueue,
    BoardNotificationQueue<BoardColumnsChanged> columnQueue,
    BoardNotificationQueue<BoardStatusesChanged> statusQueue,
    SignalRBoardChangeNotifier delivery) : IBoardChangeNotifier
{
    public Task NotifyAsync(BoardTasksChanged notification, CancellationToken ct = default)
    {
        taskQueue.Enqueue(notification, ct);
        return Task.CompletedTask;
    }

    public Task NotifyAsync(BoardStatusesChanged notification, CancellationToken ct = default)
    {
        statusQueue.Enqueue(notification, ct);
        return Task.CompletedTask;
    }

    public Task NotifyAsync(BoardColumnsChanged notification, CancellationToken ct = default)
    {
        columnQueue.Enqueue(notification, ct);
        return Task.CompletedTask;
    }

    public Task NotifyAsync(BoardResourceChanged notification, CancellationToken ct = default)
        => delivery.NotifyAsync(notification, ct);
}
