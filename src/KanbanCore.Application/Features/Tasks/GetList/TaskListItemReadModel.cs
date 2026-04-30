namespace KanbanCore.Application.Features.Tasks.GetList
{
    public sealed record TaskListItemReadModel(
        Guid Id,
        Guid BoardId,
        Guid ColumnId,
        Guid StatusId,
        string Title,
        string? AssigneeUserId,
        int Order,
        DateTime DueDate);
}
