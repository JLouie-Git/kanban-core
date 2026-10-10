namespace KanbanCore.Application.Features.Statuses.Create
{
    public sealed record CreateStatusRequest(
        string Name,
        bool IsCompleted = false
    );
}
