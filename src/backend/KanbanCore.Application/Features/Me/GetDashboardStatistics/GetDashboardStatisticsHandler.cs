using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Me.GetDashboardStatistics
{
    public sealed class GetDashboardStatisticsHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IDashboardStatisticsRepository _statisticsRepository;

        public GetDashboardStatisticsHandler(
            ICurrentUser currentUser,
            IDashboardStatisticsRepository statisticsRepository)
        {
            _currentUser = currentUser;
            _statisticsRepository = statisticsRepository;
        }

        public Task<DashboardStatisticsDto> HandleAsync(CancellationToken ct)
        {
            return _statisticsRepository.GetForUserAsync(_currentUser.UserId, ct);
        }
    }
}
