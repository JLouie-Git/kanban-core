using KanbanCore.Infrastructure.Services;

namespace KanbanCore.Api.HostedServices;

public sealed class RegistrationDeliveryHostedService(
    RegistrationQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<RegistrationDeliveryHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try {
            await foreach (var request in queue.ReadAllAsync(stoppingToken)) {
                try {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var registrationService = scope.ServiceProvider.GetRequiredService<RegistrationService>();
                    await registrationService.DeliverStartAsync(request, stoppingToken);
                } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                    break;
                } catch (Exception) {
                    // Never include queued credentials or provider exception details.
                    logger.LogWarning("Registration request processing failed.");
                }
            }
        } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
        }
    }
}
