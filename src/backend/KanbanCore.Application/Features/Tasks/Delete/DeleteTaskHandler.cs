using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Tasks.Delete
{
    public sealed class DeleteTaskHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly ITaskRepository _taskRepository;
        private readonly IBoardChangeNotifier _notifier;

        public DeleteTaskHandler(
            ICurrentUser currentUser,
            ITaskRepository taskRepository,
            IBoardChangeNotifier notifier)
        {
            _currentUser = currentUser;
            _notifier = notifier;
            _taskRepository = taskRepository;
        }

        public async Task HandleAsync(
            Guid boardId,
            Guid taskId,
            uint version,
            CancellationToken ct)
        {
            ValidateRoute(boardId, taskId);

            var task = await _taskRepository.GetTaskForUpdateAsync(
                boardId,
                taskId,
                _currentUser.UserId,
                ct);

            if (task is null)
                throw new NotFoundException("Task not found.");

            if (!task.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!task.Board.IsActive)
                throw new ConflictException("Board is inactive.");
            if (task.IsActive)
                throw new ConflictException("Task must be inactive before it can be permanently deleted.");

            await _taskRepository.DeleteAndCompactAsync(task, version, ct);

            var changeReason = BoardTaskChangeReasons.Deleted;
            var notification = new BoardTasksChanged(
                ProjectId: task.Board.ProjectId,
                BoardId: boardId,
                TaskId: task.Id,
                Reason: changeReason);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }

        private static void ValidateRoute(Guid boardId, Guid taskId)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            if (taskId == Guid.Empty)
                throw new ArgumentException("Task ID is required.", nameof(taskId));
        }
    }
}
