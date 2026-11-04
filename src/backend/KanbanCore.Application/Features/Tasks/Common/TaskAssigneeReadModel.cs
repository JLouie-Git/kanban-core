namespace KanbanCore.Application.Features.Tasks.Common;

public sealed record TaskAssigneeReadModel(
    string UserId,
    bool IsActive,
    string? DisplayName = null,
    string? UserName = null);
