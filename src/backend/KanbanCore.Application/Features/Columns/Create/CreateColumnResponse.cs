namespace KanbanCore.Application.Features.Columns.Create
{
    public sealed record CreateColumnResponse(
        Guid Id,
        Guid BoardId,
        string Name,
        int Order,
        uint Version,
        bool IsActive = true
    );
}
