using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.TaskComments.Common
{
    public sealed class TaskCommentAccessService(
        ICurrentUser currentUser,
        IBoardReadAccessService boardReadAccess,
        ITaskRepository tasks,
        ITaskCommentRepository comments)
    {
        public async Task EnsureCanReadTaskAsync(Guid boardId, Guid taskId, CancellationToken ct)
        {
            await GetAccessibleTaskAsync(boardId, taskId, ct);
        }

        public async Task EnsureCanWriteTaskAsync(Guid boardId, Guid taskId, CancellationToken ct)
        {
            var task = await GetAccessibleTaskAsync(boardId, taskId, ct);
            if (!task.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");
            if (!task.Board.IsActive)
                throw new ConflictException("Board is inactive.");
            if (!task.IsActive)
                throw new ConflictException("Task is inactive.");
        }

        public async Task<TaskComment> GetAuthoredCommentAsync(Guid taskId, Guid commentId, CancellationToken ct)
        {
            var comment = await comments.GetAsync(taskId, commentId, ct);
            if (comment is null)
                throw new NotFoundException("Comment was deleted or does not exist.");

            if (comment.AuthorUserId != currentUser.UserId)
                throw new ForbiddenException("Only the comment author can modify or delete this comment.");

            return comment;
        }

        private async Task<TaskItem> GetAccessibleTaskAsync(Guid boardId, Guid taskId, CancellationToken ct)
        {
            if (boardId == Guid.Empty || taskId == Guid.Empty)
                throw new ArgumentException("Board and task IDs are required.");

            await boardReadAccess.EnsureCanReadBoardAsync(boardId, currentUser.UserId, "Task not found.", ct);

            var task = await tasks.GetTaskForUpdateAsync(boardId, taskId, currentUser.UserId, ct);
            if (task is null)
                throw new NotFoundException("Task not found.");

            return task;
        }
    }
}
