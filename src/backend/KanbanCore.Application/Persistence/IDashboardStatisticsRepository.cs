using KanbanCore.Application.Features.Me.GetDashboardProjectOutcomes;
using KanbanCore.Application.Features.Me.GetDashboardStatistics;

namespace KanbanCore.Application.Persistence
{
    public interface IDashboardStatisticsRepository
    {
        Task<DashboardStatisticsDto> GetForUserAsync(string userId, CancellationToken ct);

        Task<DashboardProjectOutcomesReadModel?> GetProjectOutcomesForMemberAsync(
            Guid projectId, string userId, CancellationToken ct);
    }
}
