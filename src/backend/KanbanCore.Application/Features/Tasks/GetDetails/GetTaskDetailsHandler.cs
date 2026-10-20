using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Tasks.GetDetails
{
    public sealed class GetTaskDetailsHandler
    {
        private readonly IBoardReadAccessService _boardReadAccessService;
        private readonly ICurrentUser _currentUser;
        private readonly ITaskRepository _taskRepository;

        public GetTaskDetailsHandler(
            IBoardReadAccessService boardReadAccessService,
            ICurrentUser currentUser,
            ITaskRepository taskRepository)
        {
            _boardReadAccessService = boardReadAccessService;
            _currentUser = currentUser;
            _taskRepository = taskRepository;
        }

        public async Task<GetTaskDetailsResponse> HandleAsync(
            Guid boardId,
            Guid taskId,
            CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            if (taskId == Guid.Empty)
                throw new ArgumentException("Task ID is required.", nameof(taskId));

            await _boardReadAccessService.EnsureCanReadBoardAsync(
                boardId,
                _currentUser.UserId,
                "Task not found.",
                ct);

            var task = await _taskRepository.GetDetailsForUserAsync(
                boardId,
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
                task.AssigneeDisplayName,
                task.AssigneeUserName,
                task.Order,
                task.DueDate,
                task.CreatedAt,
                task.UpdatedAt,
                task.Version,
                task.IsActive,
                task.Outcome,
                task.FinishedAt);
        }
    }
}
