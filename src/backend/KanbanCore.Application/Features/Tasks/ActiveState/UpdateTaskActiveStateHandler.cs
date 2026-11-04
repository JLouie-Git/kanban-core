using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Tasks.ActiveState
{
    public sealed class UpdateTaskActiveStateHandler
    {
        private readonly ITaskRepository _repository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;

        public UpdateTaskActiveStateHandler(
            ITaskRepository repository,
            ICurrentUser currentUser,
            IBoardChangeNotifier notifier)
        {
            _repository = repository;
            _currentUser = currentUser;
            _notifier = notifier;
        }

        public async Task HandleAsync(
            Guid boardId,
            Guid taskId,
            UpdateTaskActiveStateRequest request,
            CancellationToken ct)
        {
            var context = await _repository.GetTaskActiveStateContextAsync(boardId, taskId, _currentUser.UserId, ct);
            TaskAccessChecks.EnsureTaskExists(context);

            var task = context.Task;
            TaskAccessChecks.EnsureTaskInActiveBoard(task);

            if (task.IsActive == request.IsActive)
                throw new ConflictException($"Task is already {(request.IsActive ? "active" : "inactive")}.");

            if (request.IsActive)
                EnsureTaskCanBeReactivated(context);

            _repository.SetOriginalXmin(task, request.Version);
            task.SetActiveState(request.IsActive);
            await _repository.SaveChangesAsync(ct);

            var changeReason = request.IsActive
                ? BoardTaskChangeReasons.Reactivated
                : BoardTaskChangeReasons.Deactivated;
            var notification = new BoardTasksChanged(
                ProjectId: task.Board.ProjectId,
                BoardId: boardId,
                TaskId: task.Id,
                Reason: changeReason);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }

        private static void EnsureTaskCanBeReactivated(TaskActiveStateContext context)
        {
            if (context.IsColumnInactive)
                throw new ConflictException("Task cannot be reactivated while its column is inactive.");

            if (context.IsStatusInactive)
                throw new ConflictException("Task cannot be reactivated while its status is inactive.");
        }
    }
}
