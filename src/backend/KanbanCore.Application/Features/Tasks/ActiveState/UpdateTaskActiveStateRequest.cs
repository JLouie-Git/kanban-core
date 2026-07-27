namespace KanbanCore.Application.Features.Tasks.ActiveState
{
    public sealed record UpdateTaskActiveStateRequest(bool IsActive, uint Version);
}
