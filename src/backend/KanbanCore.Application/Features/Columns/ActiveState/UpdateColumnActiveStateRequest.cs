namespace KanbanCore.Application.Features.Columns.ActiveState
{
    public sealed record UpdateColumnActiveStateRequest(bool IsActive, uint Version);
}
