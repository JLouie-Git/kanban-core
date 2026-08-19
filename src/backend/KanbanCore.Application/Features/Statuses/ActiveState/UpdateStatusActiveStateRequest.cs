namespace KanbanCore.Application.Features.Statuses.ActiveState
{
    public sealed record UpdateStatusActiveStateRequest(bool IsActive, uint Version);
}
