using KanbanCore.Application.Features.Me.GetDashboardStatistics;

namespace KanbanCore.Application.Persistence
{
    public interface IDashboardStatisticsRepository
    {
        Task<DashboardStatisticsDto> GetForUserAsync(string userId, CancellationToken ct);
    }
}
