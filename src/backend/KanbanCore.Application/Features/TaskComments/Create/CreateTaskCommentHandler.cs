using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.TaskComments.Create
{
    public sealed class CreateTaskCommentHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly TaskCommentAccessService _access;
        private readonly ITaskCommentRepository _comments;
        private readonly IUserProfileService _profiles;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public CreateTaskCommentHandler(
            ICurrentUser currentUser,
            TaskCommentAccessService access,
            ITaskCommentRepository comments,
            IUserProfileService profiles,
            IBoardChangeNotifier notifier,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _currentUser = currentUser;
            _access = access;
            _comments = comments;
            _profiles = profiles;
            _notifier = notifier;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
        }

        public async Task<TaskCommentResponse> HandleAsync(
            Guid boardId,
            Guid taskId,
            CreateTaskCommentRequest request,
            CancellationToken ct)
        {
            var activityId = Guid.NewGuid();

            // Reload and protect write permissions and parent state on every attempt.
            async Task<(Guid ProjectId, TaskCommentResponse Response)> CreateCommentAsync(CancellationToken transactionCt)
            {
                var task = await _access.GetWritableTaskAsync(boardId, taskId, transactionCt);
                TaskComment? parent = null;
                if (request.ParentCommentId is Guid parentId) {
                    parent = await _comments.GetAsync(taskId, parentId, transactionCt);
                    _access.EnsureParentCommentExists(parent);
                }

                var comment = new TaskComment(taskId, _currentUser.UserId, request.Content, parent);
                var author = await _profiles.GetByIdAsync(_currentUser.UserId, transactionCt);
                _activityRecorder.Record(TaskCommentActivity.Create(
                    task, comment, ActivityEventType.TaskCommentCreated, ActivityEventType.TaskReplyCreated, activityId));
                _comments.Add(comment);
                await _comments.SaveChangesAsync(transactionCt);

                var response = TaskCommentResponse.FromComment(comment) with {
                    AuthorDisplayName = author.DisplayName,
                    AuthorUserName = author.UserName
                };

                return (task.Board.ProjectId, response);
            }

            // The exact activity proves this creation after an uncertain commit.
            Task<bool> VerifyCommentCreatedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var result = await _unitOfWork.ExecuteAsync(
                operation: CreateCommentAsync,
                verifySucceeded: VerifyCommentCreatedAsync,
                ct: ct);

            try {
                await _notifier.NotifyAsync(new TaskCommentsChanged(result.ProjectId, boardId, taskId,
                    TaskCommentChangeReasons.Created), CancellationToken.None);
            } catch (Exception) {
                // A best-effort refresh hint must never invalidate a committed comment mutation.
            }

            return result.Response;
        }
    }
}
