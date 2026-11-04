using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.TaskComments.Get;

public sealed class GetTaskCommentHandler(TaskCommentAccessService access, ITaskCommentRepository comments)
{
    public async Task<TaskCommentSnapshotResponse> HandleAsync(
        Guid boardId, Guid taskId, Guid commentId, CancellationToken ct)
    {
        await access.EnsureCanReadTaskAsync(boardId, taskId, ct);
        var comment = await comments.GetSnapshotAsync(taskId, commentId, ct);
        access.EnsureCommentExists(comment);

        return comment;
    }
}
