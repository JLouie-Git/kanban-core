using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks.Common;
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
            ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");
            ValidationHelper.EnsureIdProvided(taskId, nameof(taskId), "Task");

            var task = await _taskRepository.GetTaskForUpdateAsync(
                boardId,
                taskId,
                _currentUser.UserId,
                ct);

            TaskAccessChecks.EnsureTaskInActiveBoard(task);

            if (task.IsActive)
                throw new ConflictException("Task must be inactive before it can be permanently deleted.");

            if (await _taskRepository.HasCommentsAsync(task.Id, ct))
                throw new ConflictException("Tasks with comments or replies cannot be permanently deleted.");

            await _taskRepository.DeleteAndCompactAsync(task, version, ct);

            var changeReason = BoardTaskChangeReasons.Deleted;
            var notification = new BoardTasksChanged(
                ProjectId: task.Board.ProjectId,
                BoardId: boardId,
                TaskId: task.Id,
                Reason: changeReason);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
