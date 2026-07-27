namespace KanbanCore.Application.Features.Columns.GetList
{
    public sealed record GetColumnListItemResponse(
        Guid Id,
        Guid BoardId,
        string Name,
        int Order,
        uint Version,
        bool IsActive = true);
}
