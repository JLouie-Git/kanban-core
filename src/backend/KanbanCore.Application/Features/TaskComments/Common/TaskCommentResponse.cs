using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.TaskComments.Common
{
    public sealed record TaskCommentResponse(
        Guid Id, Guid TaskId, Guid? ParentCommentId, string AuthorUserId,
        string Content, DateTime CreatedAt, DateTime UpdatedAt, uint Version, int ReplyCount, bool IsEdited,
        string? AuthorDisplayName = null, string? AuthorUserName = null)
    {
        public static TaskCommentResponse FromComment(TaskComment comment, int replyCount = 0)
            => new(comment.Id, comment.TaskId, comment.ParentCommentId, comment.AuthorUserId,
                comment.Content, comment.CreatedAt, comment.UpdatedAt, comment.Version,
                replyCount, comment.UpdatedAt > comment.CreatedAt);
    }
}
