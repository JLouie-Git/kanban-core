namespace KanbanCore.Application.Features.Me.GetDashboardStatistics
{
    public sealed record DashboardStatisticsDto(
        long TotalProjects,
        long OwnedProjects,
        long AssignedTasks,
        long CompletedTasks);
}
