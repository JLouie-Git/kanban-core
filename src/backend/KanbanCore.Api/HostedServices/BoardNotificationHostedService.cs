using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Api.Realtime;
using KanbanCore.Application.Features.TaskComments;

namespace KanbanCore.Api.HostedServices;

public sealed class BoardNotificationHostedService<TNotification> : BackgroundService
    where TNotification : class, IBoardChangeNotification
{
    public const int MaxConcurrentBoards = 4;
    private static readonly TimeSpan PublicationTimeout = TimeSpan.FromSeconds(10);

    private readonly BoardNotificationQueue<TNotification> _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<BoardNotificationHostedService<TNotification>> _logger;

    public BoardNotificationHostedService(
        BoardNotificationQueue<TNotification> queue,
        IServiceScopeFactory scopeFactory,
        ILogger<BoardNotificationHostedService<TNotification>> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.WhenAll(Enumerable.Range(0, MaxConcurrentBoards)
            .Select(_ => DeliverBoardsAsync(stoppingToken)));

    private async Task DeliverBoardsAsync(CancellationToken stoppingToken)
    {
        try {
            await foreach (var notification in _queue.ReadAllAsync(stoppingToken)) {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                deadline.CancelAfter(PublicationTimeout);
                try {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var delivery = scope.ServiceProvider.GetRequiredService<IBoardNotificationDelivery<TNotification>>();
                    await delivery.NotifyAsync(notification, deadline.Token);
                } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                    break;
                } catch (OperationCanceledException) when (deadline.IsCancellationRequested) {
                    _logger.LogWarning("Kanban publication timed out {NotificationType} {BoardId}",
                        typeof(TNotification).Name, notification.BoardId);
                } catch (Exception exception) {
                    _logger.LogError("Kanban publication failed {NotificationType} {BoardId} {ErrorType}",
                        typeof(TNotification).Name, notification.BoardId, exception.GetType().Name);
                } finally {
                    Guid? taskId = null;
                    if (notification is TaskCommentsChanged comments)
                        taskId = comments.TaskId;

                    _queue.Complete(notification.BoardId, taskId);
                }
            }
        } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
        }
    }
}
