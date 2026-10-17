using KanbanCore.Infrastructure.Services;

namespace KanbanCore.Api.HostedServices;

public sealed class PasswordRecoveryHostedService(
    PasswordRecoveryQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<PasswordRecoveryHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try {
            await foreach (var email in queue.ReadAllAsync(stoppingToken)) {
                try {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var recovery = scope.ServiceProvider.GetRequiredService<PasswordRecoveryService>();
                    await recovery.DeliverAsync(email, stoppingToken);
                } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                    break;
                } catch (Exception) {
                    logger.LogWarning("Password recovery processing failed.");
                }
            }
        } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
        }
    }
}
