namespace KanbanCore.Application.Features.Tasks.Update
{
    public sealed record UpdateTaskRequest(
        string? Title,
        string? Description,
        string? AssigneeUserId,
        Guid StatusId,
        DateTime? DueDate,
        uint Version);
}
