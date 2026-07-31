namespace KanbanCore.Application.Features.Columns.GetList
{
    public sealed record ColumnListItemReadModel(
        Guid Id,
        Guid BoardId,
        string Name,
        int Order,
        uint Version,
        bool IsActive = true);
}
