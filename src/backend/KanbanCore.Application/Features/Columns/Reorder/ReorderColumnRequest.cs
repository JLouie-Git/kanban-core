namespace KanbanCore.Application.Features.Columns.Reorder
{
    public sealed record ReorderColumnRequest(
        int Order,
        uint Version);
}
