namespace KanbanCore.Application.Features.Columns.Update
{
    public sealed record UpdateColumnRequest(
        string Name,
        uint Version
    );
}
