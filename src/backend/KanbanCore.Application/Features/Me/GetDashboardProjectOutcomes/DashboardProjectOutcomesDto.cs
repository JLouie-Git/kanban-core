namespace KanbanCore.Application.Features.Me.GetDashboardProjectOutcomes
{
    public sealed record DashboardProjectOutcomesDto(
        long Unfinished,
        long Completed,
        long Cancelled,
        long Rejected)
    {
        public long TotalTasks => Unfinished + Completed + Cancelled + Rejected;
    }
}
