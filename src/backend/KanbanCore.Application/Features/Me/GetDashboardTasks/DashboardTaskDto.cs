using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Me.GetDashboardTasks
{
    public sealed record DashboardTaskDto(
        Guid TaskId,
        Guid ProjectId,
        Guid BoardId,
        Guid StatusId,
        string Title,
        string ProjectName,
        string BoardName,
        string StatusName,
        StatusOutcome Outcome,
        DateTime DueDate,
        DateTime UpdatedAt);
}
