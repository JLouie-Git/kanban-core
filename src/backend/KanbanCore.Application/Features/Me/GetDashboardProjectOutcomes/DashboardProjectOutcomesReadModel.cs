namespace KanbanCore.Application.Features.Me.GetDashboardProjectOutcomes
{
    public sealed record DashboardProjectOutcomesReadModel(
        bool IsProjectActive,
        DashboardProjectOutcomesDto Outcomes);
}
