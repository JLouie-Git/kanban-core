using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.TaskComments.Create
{
    public sealed class CreateTaskCommentHandler(
        ICurrentUser currentUser,
        TaskCommentAccessService access,
        ITaskCommentRepository comments,
        IUserProfileService profiles)
    {
        public async Task<TaskCommentResponse> HandleAsync(
            Guid boardId,
            Guid taskId,
            CreateTaskCommentRequest request,
            CancellationToken ct)
        {
            await access.EnsureCanWriteTaskAsync(boardId, taskId, ct);
            TaskComment? parent = null;
            if (request.ParentCommentId is Guid parentId)
            {
                parent = await comments.GetAsync(taskId, parentId, ct);
                if (parent is null)
                    throw new NotFoundException("Parent comment not found.");
            }

            var comment = new TaskComment(taskId, currentUser.UserId, request.Content, parent);
            var author = await profiles.GetByIdAsync(currentUser.UserId, ct);
            comments.Add(comment);
            await comments.SaveChangesAsync(ct);
            return TaskCommentResponse.FromComment(comment) with {
                AuthorDisplayName = author.DisplayName,
                AuthorUserName = author.UserName
            };
        }
    }
}
