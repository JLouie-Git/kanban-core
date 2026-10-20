using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.TaskComments.GetList
{
    public sealed class GetTaskCommentsHandler(TaskCommentAccessService access, ITaskCommentRepository comments)
    {
        public async Task<IReadOnlyList<TaskCommentResponse>> HandleAsync(
            Guid boardId,
            Guid taskId,
            CancellationToken ct)
        {
            await access.EnsureCanReadTaskAsync(boardId, taskId, ct);

            var result = await comments.GetListAsync(taskId, ct);

            return result.Select(TaskCommentResponse.FromComment).ToList();
        }
    }
}
