using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Tasks.GetDetails
{
    public sealed class GetTaskDetailsHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly ITaskRepository _taskRepository;

        public GetTaskDetailsHandler(
            ICurrentUser currentUser,
            ITaskRepository taskRepository)
        {
            _currentUser = currentUser;
            _taskRepository = taskRepository;
        }

        public async Task<GetTaskDetailsResponse> HandleAsync(
            Guid columnId,
            Guid taskId,
            CancellationToken ct)
        {
            if (columnId == Guid.Empty)
                throw new ArgumentException("Column ID is required.", nameof(columnId));

            if (taskId == Guid.Empty)
                throw new ArgumentException("Task ID is required.", nameof(taskId));

            var task = await _taskRepository.GetDetailsForUserAsync(
                columnId,
                taskId,
                _currentUser.UserId,
                ct);

            if (task is null)
                throw new NotFoundException("Task not found.");

            return new GetTaskDetailsResponse(
                task.Id,
                task.BoardId,
                task.ColumnId,
                task.StatusId,
                task.Title,
                task.Description,
                task.AssigneeUserId,
                task.Order,
                task.DueDate,
                task.CreatedAt,
                task.UpdatedAt,
                task.Version);
        }
    }
}
