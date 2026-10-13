namespace KanbanCore.Application.Features.Boards.GetWorkspaceSummary
{
    public sealed record BoardWorkspaceSummaryReadModel(
        Guid Id,
        Guid ProjectId,
        string Name,
        DateTime? StartDate,
        DateTime? EndDate,
        bool IsActiveMember,
        bool IsActive,
        bool IsCompleted = false,
        DateTime? CompletedAt = null);
}
