using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.TaskComments.Get;

public sealed class GetTaskCommentHandler
{
    private readonly TaskCommentAccessService _access;
    private readonly ITaskCommentRepository _comments;

    public GetTaskCommentHandler(TaskCommentAccessService access, ITaskCommentRepository comments)
    {
        _access = access;
        _comments = comments;
    }

    public async Task<TaskCommentSnapshotResponse> HandleAsync(
        Guid boardId, Guid taskId, Guid commentId, CancellationToken ct)
    {
        await _access.EnsureCanReadTaskAsync(boardId, taskId, ct);
        var comment = await _comments.GetSnapshotAsync(taskId, commentId, ct);
        _access.EnsureCommentExists(comment);

        return comment;
    }
}
