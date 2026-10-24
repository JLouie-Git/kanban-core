using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Api.Realtime;
using KanbanCore.Application.Features.TaskComments;

namespace KanbanCore.Api.HostedServices;

public sealed class BoardNotificationHostedService<TNotification>(
    BoardNotificationQueue<TNotification> queue,
    IServiceScopeFactory scopeFactory,
    ILogger<BoardNotificationHostedService<TNotification>> logger) : BackgroundService
    where TNotification : class, IBoardChangeNotification
{
    public const int MaxConcurrentBoards = 4;
    private static readonly TimeSpan PublicationTimeout = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        => await Task.WhenAll(Enumerable.Range(0, MaxConcurrentBoards)
            .Select(_ => DeliverBoardsAsync(stoppingToken)));

    private async Task DeliverBoardsAsync(CancellationToken stoppingToken)
    {
        try {
            await foreach (var notification in queue.ReadAllAsync(stoppingToken)) {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                deadline.CancelAfter(PublicationTimeout);
                try {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var delivery = scope.ServiceProvider.GetRequiredService<IBoardNotificationDelivery<TNotification>>();
                    await delivery.NotifyAsync(notification, deadline.Token);
                } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                    break;
                } catch (OperationCanceledException) when (deadline.IsCancellationRequested) {
                    logger.LogWarning("Kanban publication timed out {NotificationType} {BoardId}",
                        typeof(TNotification).Name, notification.BoardId);
                } catch (Exception exception) {
                    logger.LogError("Kanban publication failed {NotificationType} {BoardId} {ErrorType}",
                        typeof(TNotification).Name, notification.BoardId, exception.GetType().Name);
                } finally {
                    Guid? taskId = null;
                    if (notification is TaskCommentsChanged comments)
                        taskId = comments.TaskId;

                    queue.Complete(notification.BoardId, taskId);
                }
            }
        } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
        }
    }
}
