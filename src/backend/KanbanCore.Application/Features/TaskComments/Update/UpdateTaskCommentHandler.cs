using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Features.TaskComments.Get;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Application.Common.Exceptions;

namespace KanbanCore.Application.Features.TaskComments.Update
{
    public sealed class UpdateTaskCommentHandler
    {
        private readonly TaskCommentAccessService _access;
        private readonly ITaskCommentRepository _comments;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;

        public UpdateTaskCommentHandler(
            TaskCommentAccessService access,
            ITaskCommentRepository comments,
            IBoardChangeNotifier notifier,
            IActivityRecorder activityRecorder)
        {
            _access = access;
            _comments = comments;
            _notifier = notifier;
            _activityRecorder = activityRecorder;
        }

        public async Task<TaskCommentContentResponse> HandleAsync(
            Guid boardId,
            Guid taskId,
            Guid commentId,
            UpdateTaskCommentRequest request,
            CancellationToken ct)
        {
            var task = await _access.GetAccessibleTaskAsync(boardId, taskId, ct);
            _access.EnsureCanWriteTask(task);

            var comment = await _access.GetAuthoredCommentAsync(taskId, commentId, ct);

            if (request.Version == 0)
                throw new ArgumentException("Version is required.", nameof(request));
            if (comment.Version != request.Version)
                throw new ConcurrencyException("Comment was modified by another session. Reload before trying again.");

            var previousContent = comment.Content;
            var revision = new TaskCommentRevision(comment);
            comment.UpdateContent(request.Content);
            if (comment.Content != previousContent)
                _activityRecorder.Record(TaskCommentActivity.Create(
                    task, comment, ActivityEventType.TaskCommentUpdated, ActivityEventType.TaskReplyUpdated));
            _comments.AddRevision(revision);
            _comments.SetOriginalVersion(comment, request.Version);

            await _comments.SaveChangesAsync(ct);
            try {
                await _notifier.NotifyAsync(new TaskCommentsChanged(task.Board.ProjectId, boardId, taskId,
                    TaskCommentChangeReasons.Updated), CancellationToken.None);
            } catch (Exception) {
                // A best-effort refresh hint must never invalidate a committed comment mutation.
            }

            return new TaskCommentContentResponse(
                comment.Id,
                comment.Content,
                comment.Version,
                comment.UpdatedAt,
                comment.UpdatedAt > comment.CreatedAt);
        }
    }
}
