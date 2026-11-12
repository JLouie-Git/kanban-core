using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.TaskComments.GetList
{
    public sealed class GetTaskCommentsHandler
    {
        public const int DefaultPageSize = 20;
        public const int MaximumPageSize = 100;

        private readonly TaskCommentAccessService _access;
        private readonly ITaskCommentRepository _comments;

        public GetTaskCommentsHandler(TaskCommentAccessService access, ITaskCommentRepository comments)
        {
            _access = access;
            _comments = comments;
        }

        public async Task<TaskCommentPageResponse> HandleAsync(
            Guid boardId,
            Guid taskId,
            Guid? parentCommentId,
            int? pageSize,
            string? cursor,
            CancellationToken ct)
        {
            await _access.EnsureCanReadTaskAsync(boardId, taskId, ct);

            if (pageSize is null)
                pageSize = DefaultPageSize;

            if (pageSize < 1 || pageSize > MaximumPageSize)
                throw new ArgumentException($"Page size must be between 1 and {MaximumPageSize}.", nameof(pageSize));

            if (parentCommentId is Guid parentId) {
                var parent = await _comments.GetAsync(taskId, parentId, ct);
                _access.EnsureParentCommentExists(parent);

                if (parent.ParentCommentId is not null)
                    throw new ArgumentException("Replies must be requested from a top-level comment.", nameof(parentCommentId));
            }

            var position = TaskCommentCursor.Decode(cursor, taskId, parentCommentId);
            return await _comments.GetPageAsync(taskId, parentCommentId, pageSize.Value, position, ct);
        }
    }
}
