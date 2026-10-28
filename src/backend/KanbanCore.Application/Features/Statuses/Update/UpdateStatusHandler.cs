using KanbanCore.Application.Features.Statuses.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Statuses.Update
{
    public sealed class UpdateStatusHandler
    {
        private readonly IStatusRepository _statusRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;
        private readonly ITaskRepository _taskRepository;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public UpdateStatusHandler(
            IStatusRepository statusRepository,
            ICurrentUser currentUser,
            IBoardChangeNotifier notifier,
            ITaskRepository taskRepository,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _statusRepository = statusRepository;
            _currentUser = currentUser;
            _notifier = notifier;
            _taskRepository = taskRepository;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
        }

        public async Task HandleAsync(
            Guid boardId,
            Guid statusId,
            UpdateStatusRequest request,
            CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            if (statusId == Guid.Empty)
                throw new ArgumentException("Status ID is required.", nameof(statusId));

            var name = request.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Status name is required.", nameof(request.Name));

            var userId = _currentUser.UserId;
            var activityIds = new Dictionary<Guid, Guid>();
            var statusActivityId = Guid.NewGuid();
            Guid? recordedActivityId = null;

            // Reevaluate affected tasks and record their automatic outcome transitions in the same transaction.
            async Task<Guid> UpdateStatusWithActivitiesAsync(CancellationToken transactionCt)
            {
                recordedActivityId = null;
                var status = await _statusRepository.GetOwnedStatusWithBoardAsync(statusId, userId, transactionCt);
                StatusAccessChecks.EnsureStatusInActiveBoard(status, boardId);

                var outcome = request.Outcome ?? status.Outcome;
                if (status.Name == name && status.Outcome == outcome)
                    throw new InvalidInputException("No changes detected.");

                var nameExists = await _statusRepository.StatusNameExistsAsync(status.BoardId, name, status.Id, transactionCt);
                if (nameExists)
                    throw new ConflictException("Status name already exists.");

                IReadOnlyList<TaskWorkflowState> previousTasks = [];
                if (status.Outcome != outcome)
                    previousTasks = await _taskRepository.GetWorkflowStatesForStatusAsync(statusId, transactionCt);

                var changes = new List<ActivityFieldChangeRequest>();
                if (status.Name != name)
                    changes.Add(new(ActivityFieldNames.Status.Name, status.Name, name));
                if (status.Outcome != outcome)
                    changes.Add(new(ActivityFieldNames.Status.Outcome, status.Outcome.ToString(), outcome.ToString()));

                status.Rename(name);
                status.SetOutcome(outcome);

                _statusRepository.SetOriginalXmin(status, request.Version);

                await _statusRepository.SaveChangesAsync(transactionCt);

                if (previousTasks.Count > 0) {
                    var currentTasks = (await _taskRepository.GetWorkflowStatesForStatusAsync(statusId, transactionCt))
                        .ToDictionary(task => task.TaskId);
                    foreach (var previousTask in previousTasks.OrderBy(task => task.TaskId)) {
                        var previous = previousTask;
                        var current = currentTasks[previous.TaskId];
                        // Board completion is one shared side effect; include it only once for this operation.
                        if (recordedActivityId.HasValue)
                            previous = previous with { BoardFinishedAt = current.BoardFinishedAt };

                        if (!activityIds.TryGetValue(previous.TaskId, out var activityId)) {
                            activityId = Guid.NewGuid();
                            activityIds.Add(previous.TaskId, activityId);
                        }

                        if (TaskWorkflowActivity.Record(_activityRecorder, previous, current, userId, activityId)) {
                            if (recordedActivityId is null)
                                recordedActivityId = activityId;
                        }
                    }
                }

                _activityRecorder.Record(StatusActivity.Create(status, status.Board,
                    ActivityEventType.StatusUpdated, userId, statusActivityId, changes));
                await _unitOfWork.SaveChangesAsync(transactionCt);
                return status.Board.ProjectId;
            }

            // One exact activity proves the atomic transaction committed, including all affected tasks.
            Task<bool> VerifyStatusUpdateCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(statusActivityId, verificationCt);

            var projectId = await _unitOfWork.ExecuteAsync(
                operation: UpdateStatusWithActivitiesAsync,
                verifySucceeded: VerifyStatusUpdateCommittedAsync,
                ct: ct);

            var notification = new BoardStatusesChanged(
                ProjectId: projectId,
                BoardId: boardId,
                Reason: BoardStatusChangeReasons.Updated);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
