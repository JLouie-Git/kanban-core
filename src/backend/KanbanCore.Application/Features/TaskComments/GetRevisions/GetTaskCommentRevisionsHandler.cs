using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.TaskComments.GetRevisions;

public sealed class GetTaskCommentRevisionsHandler(TaskCommentAccessService access, ITaskCommentRepository comments)
{
    public async Task<IReadOnlyList<TaskCommentRevisionResponse>> HandleAsync(
        Guid boardId, Guid taskId, Guid commentId, CancellationToken ct)
    {
        await access.EnsureCanReadTaskAsync(boardId, taskId, ct);
        var comment = await comments.GetAsync(taskId, commentId, ct);
        if (comment is null)
            throw new NotFoundException("Comment not found.");

        return await comments.GetRevisionsAsync(commentId, ct);
    }
}
