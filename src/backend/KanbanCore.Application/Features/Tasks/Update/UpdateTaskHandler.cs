using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Tasks.Update
{
    public sealed class UpdateTaskHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly ITaskRepository _taskRepository;
        private readonly IColumnRepository _columnRepository;
        private readonly IStatusRepository _statusRepository;
        private readonly IBoardChangeNotifier _notifier;

        public UpdateTaskHandler(
            ICurrentUser currentUser,
            IUserService userService,
            ITaskRepository taskRepository,
            IColumnRepository columnRepository,
            IStatusRepository statusRepository,
            IBoardChangeNotifier notifier)
        {
            _currentUser = currentUser;
            _notifier = notifier;
            _userService = userService;
            _taskRepository = taskRepository;
            _columnRepository = columnRepository;
            _statusRepository = statusRepository;
        }

        public async Task HandleAsync(
            Guid boardId,
            Guid taskId,
            UpdateTaskRequest request,
            CancellationToken ct)
        {
            ValidateRoute(boardId, taskId);

            var title = NormalizeTitle(request.Title);
            var description = NormalizeOptionalText(request.Description);
            var assigneeUserId = NormalizeOptionalText(request.AssigneeUserId);
            var dueDateUtc = NormalizeRequest(request);

            var task = await _taskRepository.GetTaskForUpdateAsync(
                boardId,
                taskId,
                _currentUser.UserId,
                ct);

            await EnsureTaskCanBeUpdatedAsync(task, request.StatusId, title, ct);
            EnsureDueDateIsNotNewlyPast(task!, dueDateUtc);
            await EnsureAssigneeCanBeAssignedAsync(task!, assigneeUserId, ct);

            if (NoChangesDetected(task!, title, description, assigneeUserId, request.StatusId, dueDateUtc))
                throw new InvalidInputException("No changes detected.");

            task!.UpdateDetails(title, description, assigneeUserId, request.StatusId, dueDateUtc);

            _taskRepository.SetOriginalXmin(task, request.Version);

            await _taskRepository.SaveChangesAsync(ct);

            var changeReason = BoardTaskChangeReasons.Updated;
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

        private static string NormalizeTitle(string? title)
        {
            var normalizedTitle = title?.Trim();
            if (string.IsNullOrWhiteSpace(normalizedTitle))
                throw new ArgumentException("Task title is required.", nameof(title));

            if (normalizedTitle.Length > TaskConstants.TitleMaxLength)
                throw new ArgumentException($"Task title must be at most {TaskConstants.TitleMaxLength} characters.", nameof(title));

            return normalizedTitle;
        }

        private static string? NormalizeOptionalText(string? value)
        {
            var normalizedValue = value?.Trim();
            return string.IsNullOrWhiteSpace(normalizedValue) ? null : normalizedValue;
        }

        private static DateTime NormalizeRequest(UpdateTaskRequest request)
        {
            if (request.StatusId == Guid.Empty)
                throw new ArgumentException("Status ID is required.", nameof(request.StatusId));

            if (request.DueDate is null)
                throw new ArgumentException("DueDate is required.", nameof(request.DueDate));

            if (request.DueDate.Value.Kind != DateTimeKind.Utc)
                throw new ArgumentException("DueDate must be UTC.", nameof(request.DueDate));

            return request.DueDate.Value;
        }

        private async Task EnsureTaskCanBeUpdatedAsync(
            TaskItem? task,
            Guid statusId,
            string title,
            CancellationToken ct)
        {
            if (task is null)
                throw new NotFoundException("Task not found.");

            if (!task.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!task.Board.IsActive)
                throw new ConflictException("Board is inactive.");
            if (!task.IsActive)
                throw new ConflictException("Task is inactive.");
            if (await _columnRepository.ColumnIsInactiveForBoardAsync(task.BoardId, task.ColumnId, ct))
                throw new ConflictException("Column is inactive.");

            var statusExists = await _taskRepository.StatusExistsForBoardAsync(task.BoardId, statusId, ct);
            if (!statusExists)
                throw new NotFoundException("Status not found.");
            if (await _statusRepository.StatusIsInactiveForBoardAsync(task.BoardId, statusId, ct))
                throw new ConflictException("Status is inactive.");

            var titleExists = await _taskRepository.TaskTitleExistsAsync(task.BoardId, title, task.Id, ct);
            if (titleExists)
                throw new ConflictException("Task title already exists.");
        }

        private static void EnsureDueDateIsNotNewlyPast(TaskItem task, DateTime dueDate)
        {
            if (dueDate.Date < DateTime.UtcNow.Date && dueDate.Date != task.DueDate.Date)
                throw new ArgumentException("DueDate cannot be earlier than today.", nameof(UpdateTaskRequest.DueDate));
        }

        private async Task EnsureAssigneeCanBeAssignedAsync(TaskItem task, string? assigneeUserId, CancellationToken ct)
        {
            if (assigneeUserId is null || assigneeUserId == task.AssigneeUserId)
                return;

            var assigneeStatus = await _userService.GetUserStatusAsync(assigneeUserId, ct);
            if (assigneeStatus is null)
                throw new NotFoundException("Assignee not found.");

            if (!assigneeStatus.IsActive)
                throw new ConflictException("Assignee is inactive.");

            var isActiveProjectMember = await _taskRepository.ActiveProjectMemberExistsAsync(
                task.Board.ProjectId,
                assigneeUserId,
                ct);
            if (!isActiveProjectMember)
                throw new ConflictException("Assignee must be an active project member.");
        }

        private static bool NoChangesDetected(
            TaskItem task,
            string title,
            string? description,
            string? assigneeUserId,
            Guid statusId,
            DateTime dueDate)
            => task.Title == title &&
                task.Description == description &&
                task.AssigneeUserId == assigneeUserId &&
                task.StatusId == statusId &&
                task.DueDate == dueDate;
    }
}
