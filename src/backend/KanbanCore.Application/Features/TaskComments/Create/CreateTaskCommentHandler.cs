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

        public CreateTaskCommentHandler(
            ICurrentUser currentUser,
            TaskCommentAccessService access,
            ITaskCommentRepository comments,
            IUserProfileService profiles,
            IBoardChangeNotifier notifier,
            IActivityRecorder activityRecorder)
        {
            _currentUser = currentUser;
            _access = access;
            _comments = comments;
            _profiles = profiles;
            _notifier = notifier;
            _activityRecorder = activityRecorder;
        }

        public async Task<TaskCommentResponse> HandleAsync(
            Guid boardId,
            Guid taskId,
            CreateTaskCommentRequest request,
            CancellationToken ct)
        {
            var task = await _access.GetAccessibleTaskAsync(boardId, taskId, ct);
            _access.EnsureCanWriteTask(task);

            TaskComment? parent = null;

            if (request.ParentCommentId is Guid parentId) {
                parent = await _comments.GetAsync(taskId, parentId, ct);
                _access.EnsureParentCommentExists(parent);
            }

            var comment = new TaskComment(taskId, _currentUser.UserId, request.Content, parent);
            var author = await _profiles.GetByIdAsync(_currentUser.UserId, ct);
            _activityRecorder.Record(TaskCommentActivity.Create(
                task, comment, ActivityEventType.TaskCommentCreated, ActivityEventType.TaskReplyCreated));
            _comments.Add(comment);
            await _comments.SaveChangesAsync(ct);

            try {
                await _notifier.NotifyAsync(new TaskCommentsChanged(task.Board.ProjectId, boardId, taskId,
                    TaskCommentChangeReasons.Created), CancellationToken.None);
            } catch (Exception) {
                // A best-effort refresh hint must never invalidate a committed comment mutation.
            }

            return TaskCommentResponse.FromComment(comment) with {
                AuthorDisplayName = author.DisplayName,
                AuthorUserName = author.UserName
            };
        }
    }
}
