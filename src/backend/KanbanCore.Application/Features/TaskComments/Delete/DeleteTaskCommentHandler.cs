using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.TaskComments.Delete
{
    public sealed class DeleteTaskCommentHandler(TaskCommentAccessService access, ITaskCommentRepository comments)
    {
        public async Task HandleAsync(
            Guid boardId,
            Guid taskId,
            Guid commentId,
            uint version,
            CancellationToken ct)
        {
            await access.EnsureCanWriteTaskAsync(boardId, taskId, ct);
            var comment = await access.GetAuthoredCommentAsync(taskId, commentId, ct);

            if (version == 0)
                throw new ArgumentException("Version is required.", nameof(version));
            if (comment.Version != version)
                throw new ConcurrencyException("Comment was modified by another session. Reload before trying again.");

            var hasReplies = await comments.HasRepliesAsync(taskId, commentId, ct);
            if (hasReplies)
                throw new ConflictException("A comment with replies cannot be deleted.");

            comments.SetOriginalVersion(comment, version);
            comments.Remove(comment);

            await comments.SaveChangesAsync(ct);
        }
    }
}
