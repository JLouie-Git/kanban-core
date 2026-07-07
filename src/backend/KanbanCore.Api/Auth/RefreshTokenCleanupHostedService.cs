using KanbanCore.Infrastructure.Services;

namespace KanbanCore.Api.Auth
{
    public sealed class RefreshTokenCleanupHostedService : BackgroundService
    {
        public static readonly TimeSpan CleanupInterval = TimeSpan.FromDays(7);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<RefreshTokenCleanupHostedService> _logger;
        private readonly TimeProvider _timeProvider;

        public RefreshTokenCleanupHostedService(
            IServiceScopeFactory scopeFactory,
            ILogger<RefreshTokenCleanupHostedService> logger,
            TimeProvider timeProvider)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _timeProvider = timeProvider;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await RunCleanupAsync(stoppingToken);

            using var timer = new PeriodicTimer(CleanupInterval, _timeProvider);
            try
            {
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    await RunCleanupAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
        }

        private async Task RunCleanupAsync(CancellationToken stoppingToken)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var cleanupService = scope.ServiceProvider.GetRequiredService<RefreshTokenCleanupService>();
                var deletedCount = await cleanupService.CleanupAsync(stoppingToken);

                if (deletedCount > 0)
                {
                    _logger.LogInformation("Deleted {DeletedCount} stale refresh tokens.", deletedCount);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Refresh token cleanup failed.");
            }
        }
    }
}
