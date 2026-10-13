using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Tasks.ActiveState
{
    public sealed class UpdateTaskActiveStateHandler
    {
        private readonly ITaskRepository _repository;
        private readonly IColumnRepository _columnRepository;
        private readonly IStatusRepository _statusRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;

        public UpdateTaskActiveStateHandler(
            ITaskRepository repository,
            IColumnRepository columnRepository,
            IStatusRepository statusRepository,
            ICurrentUser currentUser,
            IBoardChangeNotifier notifier)
        {
            _repository = repository;
            _columnRepository = columnRepository;
            _statusRepository = statusRepository;
            _currentUser = currentUser;
            _notifier = notifier;
        }

        public async Task HandleAsync(
            Guid boardId,
            Guid taskId,
            UpdateTaskActiveStateRequest request,
            CancellationToken ct)
        {
            var task = await _repository.GetTaskForUpdateAsync(boardId, taskId, _currentUser.UserId, ct);
            if (task is null)
                throw new NotFoundException("Task not found.");

            if (!task.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!task.Board.IsActive)
                throw new ConflictException("Board is inactive.");

            if (task.IsActive == request.IsActive)
                throw new ConflictException($"Task is already {(request.IsActive ? "active" : "inactive")}.");

            if (request.IsActive)
                await EnsureTaskCanBeReactivatedAsync(boardId, task, ct);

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

        private async Task EnsureTaskCanBeReactivatedAsync(Guid boardId, TaskItem task, CancellationToken ct)
        {
            if (await _columnRepository.ColumnIsInactiveForBoardAsync(boardId, task.ColumnId, ct))
                throw new ConflictException("Task cannot be reactivated while its column is inactive.");

            if (await _statusRepository.StatusIsInactiveForBoardAsync(boardId, task.StatusId, ct))
                throw new ConflictException("Task cannot be reactivated while its status is inactive.");
        }
    }
}
