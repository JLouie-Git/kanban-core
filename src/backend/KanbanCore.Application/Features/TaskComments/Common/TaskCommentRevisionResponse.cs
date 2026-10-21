namespace KanbanCore.Application.Features.TaskComments.Common;

public sealed record TaskCommentRevisionResponse(
    Guid Id, 
    Guid CommentId, 
    string Content, 
    string EditorUserId, 
    int RevisionNumber, 
    DateTime ReplacedAt,
    string? EditorDisplayName = null,
    string? EditorUserName = null);
