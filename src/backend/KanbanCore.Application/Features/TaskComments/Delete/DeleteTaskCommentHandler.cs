using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.TaskComments.Delete
{
    public sealed class DeleteTaskCommentHandler(
        TaskCommentAccessService access,
        ITaskCommentRepository comments,
        IBoardChangeNotifier notifier,
        IActivityRecorder activityRecorder)
    {
        public async Task HandleAsync(
            Guid boardId,
            Guid taskId,
            Guid commentId,
            uint version,
            CancellationToken ct)
        {
            var task = await access.GetAccessibleTaskAsync(boardId, taskId, ct);
            access.EnsureCanWriteTask(task);

            var comment = await access.GetAuthoredCommentAsync(taskId, commentId, ct);

            if (version == 0)
                throw new ArgumentException("Version is required.", nameof(version));
            if (comment.Version != version)
                throw new ConcurrencyException("Comment was modified by another session. Reload before trying again.");

            var hasReplies = await comments.HasRepliesAsync(taskId, commentId, ct);
            if (hasReplies)
                throw new ConflictException("A comment with replies cannot be deleted.");

            activityRecorder.Record(TaskCommentActivity.Create(
                task, comment, ActivityEventType.TaskCommentDeleted, ActivityEventType.TaskReplyDeleted));
            comments.SetOriginalVersion(comment, version);
            comments.Remove(comment);

            await comments.SaveChangesAsync(ct);

            try {
                await notifier.NotifyAsync(new TaskCommentsChanged(task.Board.ProjectId, boardId, taskId,
                    TaskCommentChangeReasons.Deleted), CancellationToken.None);
            } catch (Exception) {
                // A best-effort refresh hint must never invalidate a committed comment mutation.
            }
        }
    }
}
