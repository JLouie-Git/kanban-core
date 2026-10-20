using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Tasks.GetList
{
    public sealed class GetTasksHandler
    {
        private readonly IBoardReadAccessService _boardReadAccessService;
        private readonly ICurrentUser _currentUser;
        private readonly ITaskRepository _taskRepository;

        public GetTasksHandler(
            IBoardReadAccessService boardReadAccessService,
            ICurrentUser currentUser,
            ITaskRepository taskRepository)
        {
            _boardReadAccessService = boardReadAccessService;
            _currentUser = currentUser;
            _taskRepository = taskRepository;
        }

        public async Task<IReadOnlyList<GetTaskListItemResponse>> HandleAsync(
            Guid boardId,
            Guid columnId,
            CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            if (columnId == Guid.Empty)
                throw new ArgumentException("Column ID is required.", nameof(columnId));

            await _boardReadAccessService.EnsureCanReadBoardAsync(
                boardId,
                _currentUser.UserId,
                "Column not found.",
                ct);

            var tasks = await _taskRepository.GetTasksForColumnForUserAsync(
                boardId,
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
                    task.AssigneeDisplayName,
                    task.AssigneeUserName,
                    task.Order,
                    task.DueDate,
                    task.Version,
                    task.IsActive,
                    task.Outcome,
                    task.FinishedAt))
                .ToList();
        }
    }
}
