namespace KanbanCore.Application.Features.Tasks.GetList
{
    public sealed record GetTaskListItemResponse(
        Guid Id,
        Guid BoardId,
        Guid ColumnId,
        Guid StatusId,
        string Title,
        string? AssigneeUserId,
        string? AssigneeDisplayName,
        string? AssigneeUserName,
        int Order,
        DateTime DueDate,
        uint Version,
        bool IsActive = true,
        bool IsCompleted = false,
        DateTime? CompletedAt = null);
}
