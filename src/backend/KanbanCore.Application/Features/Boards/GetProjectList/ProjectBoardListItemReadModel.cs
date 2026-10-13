namespace KanbanCore.Application.Features.Boards.GetProjectList
{
    public sealed record ProjectBoardListItemReadModel(
        Guid Id,
        string Name,
        DateTime? StartDate,
        DateTime? EndDate,
        bool IsActive,
        int TaskCount,
        bool IsCompleted = false,
        DateTime? CompletedAt = null
    );
}
