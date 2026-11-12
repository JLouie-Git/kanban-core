using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Features.Columns;
using KanbanCore.Application.Features.Statuses;
using KanbanCore.Application.Features.Tasks;
using KanbanCore.Application.Features.TaskComments;

namespace KanbanCore.Api.Realtime;

public sealed class QueuedBoardChangeNotifier : IBoardChangeNotifier
{
    private readonly BoardNotificationQueue<TaskCommentsChanged> _commentQueue;
    private readonly BoardNotificationQueue<BoardTasksChanged> _taskQueue;
    private readonly BoardNotificationQueue<BoardColumnsChanged> _columnQueue;
    private readonly BoardNotificationQueue<BoardStatusesChanged> _statusQueue;
    private readonly SignalRBoardChangeNotifier _delivery;

    public QueuedBoardChangeNotifier(
        BoardNotificationQueue<TaskCommentsChanged> commentQueue,
        BoardNotificationQueue<BoardTasksChanged> taskQueue,
        BoardNotificationQueue<BoardColumnsChanged> columnQueue,
        BoardNotificationQueue<BoardStatusesChanged> statusQueue,
        SignalRBoardChangeNotifier delivery)
    {
        _commentQueue = commentQueue;
        _taskQueue = taskQueue;
        _columnQueue = columnQueue;
        _statusQueue = statusQueue;
        _delivery = delivery;
    }

    public Task NotifyAsync(TaskCommentsChanged notification, CancellationToken ct = default)
    {
        _commentQueue.Enqueue(notification, ct);
        return Task.CompletedTask;
    }

    public Task NotifyAsync(BoardTasksChanged notification, CancellationToken ct = default)
    {
        _taskQueue.Enqueue(notification, ct);
        return Task.CompletedTask;
    }

    public Task NotifyAsync(BoardStatusesChanged notification, CancellationToken ct = default)
    {
        _statusQueue.Enqueue(notification, ct);
        return Task.CompletedTask;
    }

    public Task NotifyAsync(BoardColumnsChanged notification, CancellationToken ct = default)
    {
        _columnQueue.Enqueue(notification, ct);
        return Task.CompletedTask;
    }

    public Task NotifyAsync(BoardResourceChanged notification, CancellationToken ct = default)
        => _delivery.NotifyAsync(notification, ct);
}
