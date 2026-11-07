namespace KanbanCore.Application.Features.TaskComments.Get;

public sealed record TaskCommentContentResponse(
    Guid Id,
    string Content,
    uint Version,
    DateTime UpdatedAt,
    bool IsEdited);
