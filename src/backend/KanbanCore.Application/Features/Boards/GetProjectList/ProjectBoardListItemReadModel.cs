namespace KanbanCore.Application.Features.Boards.GetProjectList
{
    public sealed record ProjectBoardListItemReadModel(
        Guid Id,
        string Name,
        DateTime? StartDate,
        DateTime? EndDate,
        bool IsActive,
        int TaskCount,
        bool IsFinished = false,
        DateTime? FinishedAt = null
    );
}
