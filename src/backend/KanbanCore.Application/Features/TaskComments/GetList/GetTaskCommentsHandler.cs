using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Application.Common.Exceptions;

namespace KanbanCore.Application.Features.TaskComments.GetList
{
    public sealed class GetTaskCommentsHandler(TaskCommentAccessService access, ITaskCommentRepository comments)
    {
        public const int DefaultPageSize = 20;
        public const int MaximumPageSize = 100;

        public async Task<TaskCommentPageResponse> HandleAsync(
            Guid boardId,
            Guid taskId,
            Guid? parentCommentId,
            int? pageSize,
            string? cursor,
            CancellationToken ct)
        {
            await access.EnsureCanReadTaskAsync(boardId, taskId, ct);

            if (pageSize is null)
                pageSize = DefaultPageSize;

            if (pageSize < 1 || pageSize > MaximumPageSize)
                throw new ArgumentException($"Page size must be between 1 and {MaximumPageSize}.", nameof(pageSize));

            if (parentCommentId is Guid parentId) {
                var parent = await comments.GetAsync(taskId, parentId, ct);
                if (parent is null)
                    throw new NotFoundException("Parent comment not found.");

                if (parent.ParentCommentId is not null)
                    throw new ArgumentException("Replies must be requested from a top-level comment.", nameof(parentCommentId));
            }

            var position = TaskCommentCursor.Decode(cursor, taskId, parentCommentId);
            return await comments.GetPageAsync(taskId, parentCommentId, pageSize.Value, position, ct);
        }
    }
}
