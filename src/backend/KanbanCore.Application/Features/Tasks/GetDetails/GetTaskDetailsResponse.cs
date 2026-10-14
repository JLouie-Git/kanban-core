using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Tasks.GetDetails
{
    public sealed record GetTaskDetailsResponse(
        Guid Id,
        Guid BoardId,
        Guid ColumnId,
        Guid StatusId,
        string Title,
        string? Description,
        string? AssigneeUserId,
        string? AssigneeDisplayName,
        string? AssigneeUserName,
        int Order,
        DateTime DueDate,
        DateTime CreatedAt,
        DateTime UpdatedAt,
        uint Version,
        bool IsActive = true,
        StatusOutcome Outcome = StatusOutcome.None,
        DateTime? FinishedAt = null);
}
