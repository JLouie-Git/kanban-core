namespace KanbanCore.Application.Features.TaskComments.Get;

public sealed record TaskCommentSnapshotResponse(
    Guid Id,
    string Content,
    uint Version,
    DateTime UpdatedAt,
    bool IsEdited,
    int ReplyCount);
