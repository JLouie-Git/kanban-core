using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Tasks.Delete
{
    public sealed class DeleteTaskHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly ITaskRepository _taskRepository;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IKanbanUnitOfWork _unitOfWork;
        private readonly IActivityRepository _activities;
        private readonly IActivityRecorder _activityRecorder;

        public DeleteTaskHandler(
            ICurrentUser currentUser,
            ITaskRepository taskRepository,
            IBoardChangeNotifier notifier,
            IKanbanUnitOfWork unitOfWork,
            IActivityRepository activities,
            IActivityRecorder activityRecorder)
        {
            _currentUser = currentUser;
            _notifier = notifier;
            _taskRepository = taskRepository;
            _unitOfWork = unitOfWork;
            _activities = activities;
            _activityRecorder = activityRecorder;
        }

        public async Task HandleAsync(
            Guid boardId,
            Guid taskId,
            uint version,
            CancellationToken ct)
        {
            ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");
            ValidationHelper.EnsureIdProvided(taskId, nameof(taskId), "Task");

            var userId = _currentUser.UserId;
            var activityId = Guid.NewGuid();

            // Reload authorization and eligibility inside every transaction attempt.
            async Task<Guid> DeleteTaskAsync(CancellationToken transactionCt)
            {
                var context = await _taskRepository.GetTaskForDeletionAsync(
                    boardId,
                    taskId,
                    userId,
                    transactionCt);

                TaskAccessChecks.EnsureTaskExists(context);

                var task = context.Task;
                TaskAccessChecks.EnsureTaskInActiveBoard(task);

                if (task.IsActive)
                    throw new ConflictException("Task must be inactive before it can be permanently deleted.");

                if (context.HasComments)
                    throw new ConflictException("Tasks with comments or replies cannot be permanently deleted.");

                if (context.HasSignificantActivity)
                    throw new ConflictException("Tasks with significant activity history cannot be permanently deleted.");

                await _activities.DeleteTaskHistoryAsync(task.Id, transactionCt);
                await _taskRepository.DeleteAndCompactAsync(task, version, transactionCt);
                // Keep only the deleted task identity in surviving parent history.
                _activityRecorder.Record(new RecordActivityRequest(
                    ActivityEventType.TaskDeleted,
                    new(task.Id.ToString(), task.Title),
                    userId,
                    Project: new(task.Board.ProjectId.ToString(), task.Board.Project.Name),
                    Board: new(task.BoardId.ToString(), task.Board.Name),
                    ActivityId: activityId));
                await _unitOfWork.SaveChangesAsync(transactionCt);
                return task.Board.ProjectId;
            }

            // Verify this exact deletion event after a lost commit acknowledgement.
            async Task<bool> VerifyTaskDeletedAsync(CancellationToken verificationCt)
                => await _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var projectId = await _unitOfWork.ExecuteAsync(
                operation: DeleteTaskAsync,
                verifySucceeded: VerifyTaskDeletedAsync,
                ct: ct);

            var changeReason = BoardTaskChangeReasons.Deleted;
            var notification = new BoardTasksChanged(
                ProjectId: projectId,
                BoardId: boardId,
                TaskId: taskId,
                Reason: changeReason);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
