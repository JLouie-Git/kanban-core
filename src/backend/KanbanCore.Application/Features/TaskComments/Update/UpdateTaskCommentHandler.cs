using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Features.TaskComments.Get;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Application.Common.Exceptions;

namespace KanbanCore.Application.Features.TaskComments.Update
{
    public sealed class UpdateTaskCommentHandler(TaskCommentAccessService access, ITaskCommentRepository comments)
    {
        public async Task<TaskCommentContentResponse> HandleAsync(
            Guid boardId,
            Guid taskId,
            Guid commentId,
            UpdateTaskCommentRequest request,
            CancellationToken ct)
        {
            await access.EnsureCanWriteTaskAsync(boardId, taskId, ct);

            var comment = await access.GetAuthoredCommentAsync(taskId, commentId, ct);

            if (request.Version == 0)
                throw new ArgumentException("Version is required.", nameof(request));
            if (comment.Version != request.Version)
                throw new ConcurrencyException("Comment was modified by another session. Reload before trying again.");

            var revision = new TaskCommentRevision(comment);
            comment.UpdateContent(request.Content);
            comments.AddRevision(revision);
            comments.SetOriginalVersion(comment, request.Version);

            await comments.SaveChangesAsync(ct);

            return new TaskCommentContentResponse(
                comment.Id,
                comment.Content,
                comment.Version,
                comment.UpdatedAt,
                comment.UpdatedAt > comment.CreatedAt);
        }
    }
}
