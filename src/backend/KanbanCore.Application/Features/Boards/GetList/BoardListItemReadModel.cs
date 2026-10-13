namespace KanbanCore.Application.Features.Boards.GetList
{
    public sealed record BoardListItemReadModel(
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
