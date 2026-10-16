using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Tasks.Position
{
    public sealed class UpdateTaskPositionHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IColumnRepository _columnRepository;
        private readonly ITaskRepository _taskRepository;
        private readonly IBoardChangeNotifier _notifier;

        public UpdateTaskPositionHandler(
            ICurrentUser currentUser,
            IColumnRepository columnRepository,
            ITaskRepository taskRepository,
            IBoardChangeNotifier notifier)
        {
            _currentUser = currentUser;
            _notifier = notifier;
            _columnRepository = columnRepository;
            _taskRepository = taskRepository;
        }

        public async Task HandleAsync(
            Guid boardId,
            Guid taskId,
            UpdateTaskPositionRequest request,
            CancellationToken ct)
        {
            ValidateRoute(boardId, taskId);
            ValidateRequest(request);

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
            if (!task.IsActive)
                throw new ConflictException("Task is inactive.");

            var targetColumnExists = await _columnRepository.ColumnExistsForBoardAsync(
                task.BoardId,
                request.TargetColumnId,
                ct);
            if (!targetColumnExists)
                throw new NotFoundException("Column not found.");
            if (await _columnRepository.ColumnIsInactiveForBoardAsync(task.BoardId, request.TargetColumnId, ct))
                throw new ConflictException("Target column is inactive.");

            await _taskRepository.MoveToPositionAsync(
                task,
                request.TargetColumnId,
                request.Order,
                request.Version,
                ct);

            var changeReason = BoardTaskChangeReasons.Moved;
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

        private static void ValidateRequest(UpdateTaskPositionRequest request)
        {
            if (request.TargetColumnId == Guid.Empty)
                throw new ArgumentException("Target column ID is required.", nameof(request.TargetColumnId));

            if (request.Order < 1)
                throw new ArgumentException("Task order must be greater than or equal to 1.", nameof(request.Order));
        }
    }
}
