using KanbanCore.Infrastructure.Services;

namespace KanbanCore.Api.HostedServices;

public sealed class RegistrationCleanupHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _clock;
    private readonly ILogger<RegistrationCleanupHostedService> _logger;

    public RegistrationCleanupHostedService(
        IServiceScopeFactory scopes,
        TimeProvider clock,
        ILogger<RegistrationCleanupHostedService> logger)
    {
        _scopes = scopes;
        _clock = clock;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), _clock);
        try {
            do {
                try {
                    using var scope = _scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<RegistrationService>().CleanupAsync(stoppingToken);
                } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                    throw;
                } catch (Exception) {
                    _logger.LogWarning("Pending registration cleanup failed.");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
        }
    }
}
