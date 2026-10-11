namespace KanbanCore.Application.Features.Statuses.Create
{
    public sealed record CreateStatusResponse(
        Guid Id,
        Guid BoardId,
        string Name,
        uint Version,
        bool IsActive = true,
        bool IsCompleted = false
    );
}
