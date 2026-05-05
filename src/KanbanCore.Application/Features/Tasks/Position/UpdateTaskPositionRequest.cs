namespace KanbanCore.Application.Features.Tasks.Position
{
    public sealed record UpdateTaskPositionRequest(
        Guid TargetColumnId,
        int Order,
        uint Version);
}
