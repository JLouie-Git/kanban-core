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
        private readonly IKanbanUnitOfWork _unitOfWork;

        public UpdateTaskCommentHandler(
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

        public async Task<TaskCommentContentResponse> HandleAsync(
            Guid boardId,
            Guid taskId,
            Guid commentId,
            UpdateTaskCommentRequest request,
            CancellationToken ct)
        {
            var activityId = Guid.NewGuid();
            var revisionId = Guid.Empty;
            var activityRecorded = false;

            // Reload authorization, activation state, and the original revision on every attempt.
            async Task<(Guid ProjectId, TaskCommentContentResponse Response)> UpdateCommentAsync(CancellationToken transactionCt)
            {
                var task = await _access.GetWritableTaskAsync(boardId, taskId, transactionCt);
                var comment = await _access.GetAuthoredCommentAsync(taskId, commentId, transactionCt);

                if (request.Version == 0)
                    throw new ArgumentException("Version is required.", nameof(request));
                if (comment.Version != request.Version)
                    throw new ConcurrencyException("Comment was modified by another session. Reload before trying again.");

                var previousContent = comment.Content;
                var revision = new TaskCommentRevision(comment);
                revisionId = revision.Id;
                comment.UpdateContent(request.Content);
                activityRecorded = comment.Content != previousContent;
                if (activityRecorded)
                    _activityRecorder.Record(TaskCommentActivity.Create(
                        task, comment, ActivityEventType.TaskCommentUpdated, ActivityEventType.TaskReplyUpdated, activityId));
                
                _comments.AddRevision(revision);
                _comments.SetOriginalVersion(comment, request.Version);
                await _comments.SaveChangesAsync(transactionCt);

                return (task.Board.ProjectId, new TaskCommentContentResponse(
                    comment.Id, comment.Content, comment.Version, comment.UpdatedAt, comment.UpdatedAt > comment.CreatedAt));
            }

            // Unchanged-content edits still save a revision, but do not create activity.
            Task<bool> VerifyCommentUpdatedAsync(CancellationToken verificationCt)
                => activityRecorded
                    ? _activityRecorder.IsRecordedAsync(activityId, verificationCt)
                    : _comments.RevisionExistsAsync(revisionId, verificationCt);

            var result = await _unitOfWork.ExecuteAsync(
                operation: UpdateCommentAsync,
                verifySucceeded: VerifyCommentUpdatedAsync,
                ct: ct);

            try {
                await _notifier.NotifyAsync(new TaskCommentsChanged(result.ProjectId, boardId, taskId,
                    TaskCommentChangeReasons.Updated), CancellationToken.None);
            } catch (Exception) {
                // A best-effort refresh hint must never invalidate a committed comment mutation.
            }

            return result.Response;
        }
    }
}
