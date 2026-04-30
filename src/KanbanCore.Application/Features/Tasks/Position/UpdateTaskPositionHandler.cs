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

        public UpdateTaskPositionHandler(
            ICurrentUser currentUser,
            IColumnRepository columnRepository,
            ITaskRepository taskRepository)
        {
            _currentUser = currentUser;
            _columnRepository = columnRepository;
            _taskRepository = taskRepository;
        }

        public async Task HandleAsync(
            Guid columnId,
            Guid taskId,
            UpdateTaskPositionRequest request,
            CancellationToken ct)
        {
            ValidateRoute(columnId, taskId);
            ValidateRequest(request);

            var task = await _taskRepository.GetTaskForUpdateAsync(
                columnId,
                taskId,
                _currentUser.UserId,
                ct);

            if (task is null)
                throw new NotFoundException("Task not found.");

            if (!task.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!task.Board.IsActive)
                throw new ConflictException("Board is inactive.");

            var targetColumnExists = await _columnRepository.ColumnExistsForBoardAsync(
                task.BoardId,
                request.TargetColumnId,
                ct);
            if (!targetColumnExists)
                throw new NotFoundException("Column not found.");

            await _taskRepository.MoveToPositionAsync(
                task,
                request.TargetColumnId,
                request.Order,
                request.Version,
                ct);
        }

        private static void ValidateRoute(Guid columnId, Guid taskId)
        {
            if (columnId == Guid.Empty)
                throw new ArgumentException("Column ID is required.", nameof(columnId));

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
