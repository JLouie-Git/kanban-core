using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.TaskComments.Delete
{
    public sealed class DeleteTaskCommentHandler
    {
        private readonly TaskCommentAccessService _access;
        private readonly ITaskCommentRepository _comments;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public DeleteTaskCommentHandler(
            TaskCommentAccessService access,
            ITaskCommentRepository comments,
            IBoardChangeNotifier notifier,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _access = access;
            _comments = comments;
            _notifier = notifier;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
        }

        public async Task HandleAsync(
            Guid boardId,
            Guid taskId,
            Guid commentId,
            uint version,
            CancellationToken ct)
        {
            var activityId = Guid.NewGuid();

            // Keep access checks and the deletion in the same protected transaction.
            async Task<Guid> DeleteCommentAsync(CancellationToken transactionCt)
            {
                var task = await _access.GetWritableTaskAsync(boardId, taskId, transactionCt);
                var comment = await _access.GetAuthoredCommentAsync(taskId, commentId, transactionCt);

                if (version == 0)
                    throw new ArgumentException("Version is required.", nameof(version));
                if (comment.Version != version)
                    throw new ConcurrencyException("Comment was modified by another session. Reload before trying again.");

                var hasReplies = await _comments.HasRepliesAsync(taskId, commentId, transactionCt);
                if (hasReplies)
                    throw new ConflictException("A comment with replies cannot be deleted.");

                _activityRecorder.Record(TaskCommentActivity.Create(
                    task, comment, ActivityEventType.TaskCommentDeleted, ActivityEventType.TaskReplyDeleted, activityId));
                
                _comments.SetOriginalVersion(comment, version);
                _comments.Remove(comment);
                await _comments.SaveChangesAsync(transactionCt);
                return task.Board.ProjectId;
            }

            // Preserve successful deletion when the commit acknowledgement is lost.
            Task<bool> VerifyCommentDeletedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var projectId = await _unitOfWork.ExecuteAsync(
                operation: DeleteCommentAsync,
                verifySucceeded: VerifyCommentDeletedAsync,
                ct: ct);

            try {
                await _notifier.NotifyAsync(new TaskCommentsChanged(projectId, boardId, taskId,
                    TaskCommentChangeReasons.Deleted), CancellationToken.None);
            } catch (Exception) {
                // A best-effort refresh hint must never invalidate a committed comment mutation.
            }
        }
    }
}
