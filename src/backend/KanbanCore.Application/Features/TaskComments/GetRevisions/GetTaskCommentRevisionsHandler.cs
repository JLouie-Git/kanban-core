using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.TaskComments.GetRevisions;

public sealed class GetTaskCommentRevisionsHandler
{
    private readonly TaskCommentAccessService _access;
    private readonly ITaskCommentRepository _comments;

    public GetTaskCommentRevisionsHandler(TaskCommentAccessService access, ITaskCommentRepository comments)
    {
        _access = access;
        _comments = comments;
    }

    public async Task<IReadOnlyList<TaskCommentRevisionResponse>> HandleAsync(
        Guid boardId, Guid taskId, Guid commentId, CancellationToken ct)
    {
        await _access.EnsureCanReadTaskAsync(boardId, taskId, ct);
        var comment = await _comments.GetAsync(taskId, commentId, ct);
        _access.EnsureCommentExists(comment, "Comment not found.");

        return await _comments.GetRevisionsAsync(commentId, ct);
    }
}
