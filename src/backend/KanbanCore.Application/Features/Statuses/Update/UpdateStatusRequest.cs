namespace KanbanCore.Application.Features.Statuses.Update
{
    public sealed record UpdateStatusRequest(
        string Name,
        uint Version,
        bool IsCompleted = false
    );
}
