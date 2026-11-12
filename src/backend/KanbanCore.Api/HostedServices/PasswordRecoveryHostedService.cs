using KanbanCore.Infrastructure.Services;

namespace KanbanCore.Api.HostedServices;

public sealed class PasswordRecoveryHostedService : BackgroundService
{
    private readonly PasswordRecoveryQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PasswordRecoveryHostedService> _logger;

    public PasswordRecoveryHostedService(
        PasswordRecoveryQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<PasswordRecoveryHostedService> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try {
            await foreach (var email in _queue.ReadAllAsync(stoppingToken)) {
                try {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var recovery = scope.ServiceProvider.GetRequiredService<PasswordRecoveryService>();
                    await recovery.DeliverAsync(email, stoppingToken);
                } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                    break;
                } catch (Exception) {
                    _logger.LogWarning("Password recovery processing failed.");
                }
            }
        } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
        }
    }
}
