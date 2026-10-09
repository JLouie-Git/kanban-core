namespace KanbanCore.Api.Realtime;

public sealed class BoardColumnNotificationHostedService(
    BoardColumnNotificationQueue queue, IServiceScopeFactory scopeFactory,
    ILogger<BoardColumnNotificationHostedService> logger) : BackgroundService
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
                    var delivery = scope.ServiceProvider.GetRequiredService<SignalRBoardChangeNotifier>();
                    await delivery.NotifyAsync(notification, deadline.Token);
                } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                    break;
                } catch (OperationCanceledException) when (deadline.IsCancellationRequested) {
                    logger.LogWarning("Kanban column publication timed out {BoardId}", notification.BoardId);
                } catch (Exception exception) {
                    logger.LogError("Kanban column publication failed {BoardId} {ErrorType}",
                        notification.BoardId, exception.GetType().Name);
                } finally {
                    queue.Complete(notification.BoardId);
                }
            }
        } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
        }
    }
}
