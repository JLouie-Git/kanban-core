using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.TaskComments.Update
{
    public sealed class UpdateTaskCommentHandler(TaskCommentAccessService access, ITaskCommentRepository comments)
    {
        public async Task HandleAsync(
            Guid boardId,
            Guid taskId,
            Guid commentId,
            UpdateTaskCommentRequest request,
            CancellationToken ct)
        {
            await access.EnsureCanWriteTaskAsync(boardId, taskId, ct);

            var comment = await access.GetAuthoredCommentAsync(taskId, commentId, ct);

            var revision = new TaskCommentRevision(comment);
            comment.UpdateContent(request.Content);
            comments.AddRevision(revision);
            comments.SetOriginalVersion(comment, request.Version);

            await comments.SaveChangesAsync(ct);
        }
    }
}
