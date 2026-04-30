using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Tasks.GetList
{
    public sealed class GetTasksHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly ITaskRepository _taskRepository;

        public GetTasksHandler(
            ICurrentUser currentUser,
            ITaskRepository taskRepository)
        {
            _currentUser = currentUser;
            _taskRepository = taskRepository;
        }

        public async Task<IReadOnlyList<GetTaskListItemResponse>> HandleAsync(
            Guid columnId,
            CancellationToken ct)
        {
            if (columnId == Guid.Empty)
                throw new ArgumentException("Column ID is required.", nameof(columnId));

            var tasks = await _taskRepository.GetTasksForColumnForUserAsync(
                columnId,
                _currentUser.UserId,
                ct);

            if (tasks is null)
                throw new NotFoundException("Column not found.");

            return tasks
                .Select(task => new GetTaskListItemResponse(
                    task.Id,
                    task.BoardId,
                    task.ColumnId,
                    task.StatusId,
                    task.Title,
                    task.AssigneeUserId,
                    task.Order,
                    task.DueDate))
                .ToList();
        }
    }
}
