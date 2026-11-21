using KanbanCore.Infrastructure.Services;

namespace KanbanCore.Api.HostedServices;

public sealed class RegistrationDeliveryHostedService : BackgroundService
{
    private readonly RegistrationQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<RegistrationDeliveryHostedService> _logger;

    public RegistrationDeliveryHostedService(
        RegistrationQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<RegistrationDeliveryHostedService> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try {
            await foreach (var request in _queue.ReadAllAsync(stoppingToken)) {
                try {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var registrationService = scope.ServiceProvider.GetRequiredService<RegistrationService>();
                    await registrationService.DeliverAsync(request, stoppingToken);
                } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                    break;
                } catch (Exception) {
                    // Never include queued credentials or provider exception details.
                    _logger.LogWarning("Registration request processing failed.");
                }
            }
        } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
        }
    }
}
