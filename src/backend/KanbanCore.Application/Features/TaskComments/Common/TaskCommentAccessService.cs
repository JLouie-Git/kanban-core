using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Features.Tasks.Common;

namespace KanbanCore.Application.Features.TaskComments.Common
{
    public sealed class TaskCommentAccessService
    {
        private readonly ICurrentUser _currentUser;
        private readonly IBoardReadAccessService _boardReadAccess;
        private readonly ITaskRepository _tasks;
        private readonly ITaskCommentRepository _comments;

        public TaskCommentAccessService(
            ICurrentUser currentUser,
            IBoardReadAccessService boardReadAccess,
            ITaskRepository tasks,
            ITaskCommentRepository comments)
        {
            _currentUser = currentUser;
            _boardReadAccess = boardReadAccess;
            _tasks = tasks;
            _comments = comments;
        }

        public void EnsureCommentExists<T>([NotNull] T? comment,
            string notFoundMessage = "Comment was deleted or does not exist.")
        {
            if (comment is null)
                throw new NotFoundException(notFoundMessage);
        }

        public void EnsureParentCommentExists([NotNull] TaskComment? parent)
        {
            if (parent is null)
                throw new NotFoundException("Parent comment not found.");
        }

        public Task EnsureCanReadTaskAsync(Guid boardId, Guid taskId, CancellationToken ct)
        {
            return GetAccessibleTaskAsync(boardId, taskId, ct);
        }

        public void EnsureCanWriteTask(TaskItem task)
        {
            if (!task.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");
            if (!task.Board.IsActive)
                throw new ConflictException("Board is inactive.");
            if (!task.IsActive)
                throw new ConflictException("Task is inactive.");
        }

        public async Task<TaskComment> GetAuthoredCommentAsync(Guid taskId, Guid commentId, CancellationToken ct)
        {
            var comment = await _comments.GetAsync(taskId, commentId, ct);
            EnsureCommentExists(comment);

            if (comment.AuthorUserId != _currentUser.UserId)
                throw new ForbiddenException("Only the comment author can modify or delete this comment.");

            return comment;
        }

        public async Task<TaskItem> GetAccessibleTaskAsync(Guid boardId, Guid taskId, CancellationToken ct)
        {
            if (boardId == Guid.Empty || taskId == Guid.Empty)
                throw new ArgumentException("Board and task IDs are required.");

            await _boardReadAccess.EnsureCanReadBoardAsync(boardId, _currentUser.UserId, "Task not found.", ct);

            var task = await _tasks.GetTaskForUpdateAsync(boardId, taskId, _currentUser.UserId, ct);
            TaskAccessChecks.EnsureTaskExists(task);

            return task;
        }

        public async Task<TaskItem> GetWritableTaskAsync(Guid boardId, Guid taskId, CancellationToken ct)
        {
            var task = await GetAccessibleTaskAsync(boardId, taskId, ct);
            await _comments.LockWriteContextAsync(task.Board.ProjectId, boardId, taskId, _currentUser.UserId, ct);
            EnsureCanWriteTask(task);
            return task;
        }
    }
}
