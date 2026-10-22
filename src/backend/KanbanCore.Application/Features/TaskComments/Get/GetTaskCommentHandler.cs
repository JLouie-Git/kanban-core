using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.TaskComments.Get;

public sealed class GetTaskCommentHandler(TaskCommentAccessService access, ITaskCommentRepository comments)
{
    public async Task<TaskCommentContentResponse> HandleAsync(
        Guid boardId, Guid taskId, Guid commentId, CancellationToken ct)
    {
        await access.EnsureCanReadTaskAsync(boardId, taskId, ct);
        var comment = await comments.GetAsync(taskId, commentId, ct);
        if (comment is null)
            throw new NotFoundException("Comment was deleted or does not exist.");

        return new TaskCommentContentResponse(
            comment.Id, comment.Content, comment.Version, comment.UpdatedAt, comment.UpdatedAt > comment.CreatedAt);
    }
}
