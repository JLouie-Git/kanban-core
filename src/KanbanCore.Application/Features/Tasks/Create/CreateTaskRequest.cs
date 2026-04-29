namespace KanbanCore.Application.Features.Tasks.Create
{
    public sealed record CreateTaskRequest(
        string? Title,
        string? Description,
        string? AssigneeUserId,
        int Order,
        Guid StatusId,
        DateTime? DueDate);
}
