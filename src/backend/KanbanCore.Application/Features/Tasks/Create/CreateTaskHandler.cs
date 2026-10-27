using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.Tasks.Create
{
    public sealed class CreateTaskHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly ITaskRepository _taskRepository;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public CreateTaskHandler(
            ICurrentUser currentUser,
            IUserService userService,
            ITaskRepository taskRepository,
            IBoardChangeNotifier notifier,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _currentUser = currentUser;
            _notifier = notifier;
            _userService = userService;
            _taskRepository = taskRepository;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
        }

        public async Task<CreateTaskResponse> HandleAsync(
            Guid boardId,
            CreateTaskRequest request,
            CancellationToken ct)
        {
            ValidateRoute(boardId);

            var title = NormalizeTitle(request.Title);
            var description = NormalizeOptionalText(request.Description);
            var assigneeUserId = NormalizeOptionalText(request.AssigneeUserId);
            var dueDateUtc = NormalizeAndValidateRequest(request);

            var actorUserId = _currentUser.UserId;
            TaskItem? task = null;
            var activityId = Guid.NewGuid();

            // Refresh access checks and historical context inside every transaction attempt.
            async Task<(Status Status, Guid ProjectId, string? AssigneeDisplayName, string? AssigneeUserName)>
                CreateTaskWithActivityAsync(CancellationToken transactionCt)
            {
                var board = await _taskRepository.GetBoardForTaskCreateAsync(
                    boardId, request.ColumnId, actorUserId, transactionCt);

                EnsureBoardCanAcceptTask(board, request.ColumnId, request.StatusId, title);
                await EnsureAssigneeCanBeAssignedAsync(board, assigneeUserId, transactionCt);
                var assigneeIdentity = await GetAssigneeIdentityAsync(assigneeUserId, transactionCt);

                // Keep the task ID stable while preserving validation before domain construction.
                if (task is null) {
                    task = new TaskItem(boardId, request.ColumnId, request.StatusId, title, request.Order,
                        dueDateUtc, description, assigneeUserId);
                }

                task.SetOrder(request.Order);
                var status = await _taskRepository.AddAtOrderAsync(task, transactionCt);
                var taskSnapshot = new ActivityEntitySnapshot(task.Id.ToString(), task.Title);

                _activityRecorder.Record(new RecordActivityRequest(
                    ActivityEventType.TaskCreated,
                    taskSnapshot,
                    actorUserId,
                    Project: new ActivityEntitySnapshot(board!.ProjectId.ToString(), board.Project.Name),
                    Board: new ActivityEntitySnapshot(board.Id.ToString(), board.Name),
                    Task: taskSnapshot,
                    ActivityId: activityId));

                await _unitOfWork.SaveChangesAsync(transactionCt);
                return (status, board.ProjectId, assigneeIdentity.DisplayName, assigneeIdentity.UserName);
            }

            // This exact history record proves the workflow committed, even if the task is later deleted.
            Task<bool> VerifyTaskCreationCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var creation = await _unitOfWork.ExecuteAsync(
                operation: CreateTaskWithActivityAsync,
                verifySucceeded: VerifyTaskCreationCommittedAsync,
                ct: ct);

            var createdTask = task!;
            var changeReason = BoardTaskChangeReasons.Created;
            var notification = new BoardTasksChanged(
                ProjectId: creation.ProjectId,
                BoardId: boardId,
                TaskId: createdTask.Id,
                Reason: changeReason);

            await _notifier.NotifyAsync(notification, CancellationToken.None);

            return new CreateTaskResponse(
                createdTask.Id,
                createdTask.BoardId,
                createdTask.ColumnId,
                createdTask.StatusId,
                createdTask.Title,
                createdTask.Description,
                createdTask.AssigneeUserId,
                creation.AssigneeDisplayName,
                creation.AssigneeUserName,
                createdTask.Order,
                createdTask.DueDate,
                createdTask.CreatedAt,
                createdTask.UpdatedAt,
                createdTask.Version,
                createdTask.IsActive,
                creation.Status.Outcome,
                createdTask.FinishedAt);
        }

        private static void ValidateRoute(Guid boardId)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));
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

        private static DateTime NormalizeAndValidateRequest(CreateTaskRequest request)
        {
            if (request.Order < 1)
                throw new ArgumentException("Task order must be greater than or equal to 1.", nameof(request.Order));

            if (request.ColumnId == Guid.Empty)
                throw new ArgumentException("Column ID is required.", nameof(request.ColumnId));

            if (request.StatusId == Guid.Empty)
                throw new ArgumentException("Status ID is required.", nameof(request.StatusId));

            if (request.DueDate is null)
                throw new ArgumentException("DueDate is required.", nameof(request.DueDate));

            if (request.DueDate.Value.Kind != DateTimeKind.Utc)
                throw new ArgumentException("DueDate must be UTC.", nameof(request.DueDate));

            var dueDate = request.DueDate.Value;
            if (dueDate.Date < DateTime.UtcNow.Date)
                throw new ArgumentException("DueDate cannot be earlier than today.", nameof(request.DueDate));

            return dueDate;
        }

        private static void EnsureBoardCanAcceptTask(Board? board, Guid columnId, Guid statusId, string title)
        {
            if (board is null)
                throw new NotFoundException("Column not found.");

            TaskAccessChecks.EnsureActiveBoard(board);

            var column = board.Columns.Single(column => column.Id == columnId);
            if (!column.IsActive)
                throw new ConflictException("Column is inactive.");

            var status = board.Statuses.SingleOrDefault(status => status.Id == statusId);
            if (status is null)
                throw new NotFoundException("Status not found.");
            if (!status.IsActive)
                throw new ConflictException("Status is inactive.");

            var normalizedTitle = NameNormalizer.Normalize(title);
            if (board.TaskItems.Any(task => task.NormalizedTitle == normalizedTitle))
                throw new ConflictException("Task title already exists.");
        }

        private async Task EnsureAssigneeCanBeAssignedAsync(Board? board, string? assigneeUserId, CancellationToken ct)
        {
            if (assigneeUserId is null)
                return;

            var assigneeStatus = await _userService.GetUserStatusAsync(assigneeUserId, ct);
            if (assigneeStatus is null)
                throw new NotFoundException("Assignee not found.");

            if (!assigneeStatus.IsActive)
                throw new ConflictException("Assignee is inactive.");

            var isActiveProjectMember = board!.Project.Members
                .Any(member => member.UserId == assigneeUserId && member.IsActive);

            if (!isActiveProjectMember)
                throw new ConflictException("Assignee must be an active project member.");
        }

        private async Task<(string? DisplayName, string? UserName)> GetAssigneeIdentityAsync(
            string? assigneeUserId,
            CancellationToken ct)
        {
            if (assigneeUserId is null)
                return (null, null);

            var assignee = await _userService.GetUserDetailsAsync(assigneeUserId, ct);
            return (assignee.DisplayName, assignee.UserName);
        }
    }
}
