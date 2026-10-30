using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.TaskComments.Create
{
    public sealed class CreateTaskCommentHandler(
        ICurrentUser currentUser,
        TaskCommentAccessService access,
        ITaskCommentRepository comments,
        IUserProfileService profiles,
        IBoardChangeNotifier notifier,
        IActivityRecorder activityRecorder)
    {
        public async Task<TaskCommentResponse> HandleAsync(
            Guid boardId,
            Guid taskId,
            CreateTaskCommentRequest request,
            CancellationToken ct)
        {
            var task = await access.GetAccessibleTaskAsync(boardId, taskId, ct);
            access.EnsureCanWriteTask(task);

            TaskComment? parent = null;

            if (request.ParentCommentId is Guid parentId) {
                parent = await comments.GetAsync(taskId, parentId, ct);
                if (parent is null)
                    throw new NotFoundException("Parent comment not found.");
            }

            var comment = new TaskComment(taskId, currentUser.UserId, request.Content, parent);
            var author = await profiles.GetByIdAsync(currentUser.UserId, ct);
            activityRecorder.Record(TaskCommentActivity.Create(
                task, comment, ActivityEventType.TaskCommentCreated, ActivityEventType.TaskReplyCreated));
            comments.Add(comment);
            await comments.SaveChangesAsync(ct);

            try {
                await notifier.NotifyAsync(new TaskCommentsChanged(task.Board.ProjectId, boardId, taskId,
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
