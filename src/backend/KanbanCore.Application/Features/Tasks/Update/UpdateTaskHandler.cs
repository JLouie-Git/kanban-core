using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;
using System.Globalization;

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
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public UpdateTaskHandler(
            ICurrentUser currentUser,
            IUserService userService,
            ITaskRepository taskRepository,
            IColumnRepository columnRepository,
            IStatusRepository statusRepository,
            IBoardChangeNotifier notifier,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _currentUser = currentUser;
            _notifier = notifier;
            _userService = userService;
            _taskRepository = taskRepository;
            _columnRepository = columnRepository;
            _statusRepository = statusRepository;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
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

            if (request.StatusId == Guid.Empty)
                throw new ArgumentException("Status ID is required.", nameof(request.StatusId));

            var dueDateUtc = NormalizeDueDate(request.DueDate);

            var actorUserId = _currentUser.UserId;
            var activityId = Guid.NewGuid();

            // Reload and validate each attempt so history describes the write that commits.
            async Task<Guid> UpdateTaskWithActivityAsync(CancellationToken transactionCt)
            {
                var task = await _taskRepository.GetTaskForUpdateAsync(
                    boardId,
                    taskId,
                    actorUserId,
                    transactionCt);

                await EnsureTaskCanBeUpdatedAsync(task, request.StatusId, title, transactionCt);
                EnsureDueDateIsNotNewlyPast(task!, dueDateUtc);
                await EnsureAssigneeCanBeAssignedAsync(task!, assigneeUserId, transactionCt);

                if (NoChangesDetected(task!, title, description, assigneeUserId, request.StatusId, dueDateUtc))
                    throw new InvalidInputException("No changes detected.");

                var changes = await GetFieldChangesAsync(task!, title, description, assigneeUserId, dueDateUtc, transactionCt);
                var statusChanged = task!.StatusId != request.StatusId;
                var previousWorkflow = statusChanged
                    ? await _taskRepository.GetWorkflowStateAsync(taskId, transactionCt)
                    : null;
                task!.UpdateDetails(title, description, assigneeUserId, request.StatusId, dueDateUtc);

                _taskRepository.SetOriginalXmin(task, request.Version);

                if (previousWorkflow is not null) {
                    await _taskRepository.SaveChangesAsync(transactionCt);
                    var currentWorkflow = await _taskRepository.GetWorkflowStateAsync(taskId, transactionCt);
                    TaskWorkflowActivity.Record(_activityRecorder, previousWorkflow, currentWorkflow, actorUserId, activityId, changes);
                } else if (changes.Count > 0) {
                    var snapshot = new ActivityEntitySnapshot(task.Id.ToString(), task.Title);
                    _activityRecorder.Record(
                        new RecordActivityRequest(
                            ActivityEventType.TaskUpdated, 
                            snapshot, 
                            actorUserId,
                            Project: new ActivityEntitySnapshot(task.Board.ProjectId.ToString(), task.Board.Project.Name),
                            Board: new ActivityEntitySnapshot(task.BoardId.ToString(), task.Board.Name),
                            Task: snapshot, 
                            FieldChanges: changes, 
                            ActivityId: activityId)
                        );
                }

                await _taskRepository.SaveChangesAsync(transactionCt);
                return task.Board.ProjectId;
            }

            // Every meaningful edit has one stable activity proving that the whole workflow committed.
            Task<bool> VerifyTaskUpdateCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var projectId = await _unitOfWork.ExecuteAsync(
                operation: UpdateTaskWithActivityAsync,
                verifySucceeded: VerifyTaskUpdateCommittedAsync,
                ct: ct);

            var changeReason = BoardTaskChangeReasons.Updated;
            var notification = new BoardTasksChanged(
                ProjectId: projectId,
                BoardId: boardId,
                TaskId: taskId,
                Reason: changeReason);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }

        private async Task<List<ActivityFieldChangeRequest>> GetFieldChangesAsync(
            TaskItem task, string title, string? description, string? assigneeUserId, DateTime dueDate, CancellationToken ct)
        {
            var changes = new List<ActivityFieldChangeRequest>();
            if (task.Title != title)
                changes.Add(
                    new(ActivityFieldNames.Task.Title,
                        task.Title, 
                        title)
                    );

            if (task.Description != description)
                changes.Add(
                    new(ActivityFieldNames.Task.Description,
                        task.Description, 
                        description)
                    );

            if (task.DueDate != dueDate)
                changes.Add(
                    new(ActivityFieldNames.Task.DueDate,
                        task.DueDate.ToString("O", CultureInfo.InvariantCulture),
                        dueDate.ToString("O", CultureInfo.InvariantCulture))
                    );

            if (task.AssigneeUserId != assigneeUserId) {
                var oldLabel = await GetAssigneeLabelAsync(task.AssigneeUserId, ct);
                var newLabel = await GetAssigneeLabelAsync(assigneeUserId, ct);
                changes.Add(new(ActivityFieldNames.Task.AssigneeUserId, task.AssigneeUserId, assigneeUserId, oldLabel, newLabel));
            }

            return changes;
        }

        private async Task<string?> GetAssigneeLabelAsync(string? userId, CancellationToken ct)
        {
            if (userId is null)
                return null;

            try {
                var user = await _userService.GetUserDetailsAsync(userId, ct);
                if (!string.IsNullOrWhiteSpace(user.DisplayName))
                    return user.DisplayName;
                if (!string.IsNullOrWhiteSpace(user.UserName))
                    return user.UserName;
                return userId;
            } catch (NotFoundException) {
                // A removed account must not prevent clearing an existing assignment.
                return userId;
            }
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

        private static DateTime NormalizeDueDate(DateTime? dueDate)
        {
            if (dueDate is null)
                throw new ArgumentException("DueDate is required.", nameof(UpdateTaskRequest.DueDate));

            if (dueDate.Value.Kind != DateTimeKind.Utc)
                throw new ArgumentException("DueDate must be UTC.", nameof(UpdateTaskRequest.DueDate));

            // PostgreSQL timestamps store microseconds; compare and record the value it will persist.
            var normalizedTicks = dueDate.Value.Ticks - dueDate.Value.Ticks % TimeSpan.TicksPerMicrosecond;
            return new DateTime(normalizedTicks, DateTimeKind.Utc);
        }

        private async Task EnsureTaskCanBeUpdatedAsync(
            TaskItem? task,
            Guid statusId,
            string title,
            CancellationToken ct)
        {
            TaskAccessChecks.EnsureTaskInActiveBoard(task);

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
