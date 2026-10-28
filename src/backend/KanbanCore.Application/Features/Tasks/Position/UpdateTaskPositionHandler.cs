using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Tasks.Position
{
    public sealed class UpdateTaskPositionHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IColumnRepository _columnRepository;
        private readonly ITaskRepository _taskRepository;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public UpdateTaskPositionHandler(
            ICurrentUser currentUser,
            IColumnRepository columnRepository,
            ITaskRepository taskRepository,
            IBoardChangeNotifier notifier,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _currentUser = currentUser;
            _notifier = notifier;
            _columnRepository = columnRepository;
            _taskRepository = taskRepository;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
        }

        public async Task HandleAsync(
            Guid boardId,
            Guid taskId,
            UpdateTaskPositionRequest request,
            CancellationToken ct)
        {
            ValidateRoute(boardId, taskId);
            ValidateRequest(request);

            var actorUserId = _currentUser.UserId;
            var activityId = Guid.NewGuid();
            var recorded = false;
            uint writtenVersion = 0;

            // Recheck access and workflow state within every serializable attempt.
            async Task<Guid> MoveTaskWithActivityAsync(CancellationToken transactionCt)
            {
                var task = await _taskRepository.GetTaskForUpdateAsync(
                    boardId,
                    taskId,
                    actorUserId,
                    transactionCt);

                TaskAccessChecks.EnsureTaskInActiveBoard(task);

                if (!task.IsActive)
                    throw new ConflictException("Task is inactive.");

                var targetColumnExists = await _columnRepository.ColumnExistsForBoardAsync(
                    task.BoardId,
                    request.TargetColumnId,
                    transactionCt);
                if (!targetColumnExists)
                    throw new NotFoundException("Column not found.");

                if (await _columnRepository.ColumnIsInactiveForBoardAsync(task.BoardId, request.TargetColumnId, transactionCt))
                    throw new ConflictException("Target column is inactive.");

                var previous = task.ColumnId != request.TargetColumnId
                    ? await _taskRepository.GetWorkflowStateAsync(task.Id, transactionCt)
                    : null;

                await _taskRepository.MoveToPositionAsync(
                    task,
                    request.TargetColumnId,
                    request.Order,
                    request.Version,
                    transactionCt);

                recorded = false;
                if (previous is not null) {
                    var current = await _taskRepository.GetWorkflowStateAsync(task.Id, transactionCt);
                    recorded = TaskWorkflowActivity.Record(_activityRecorder, previous, current, actorUserId, activityId);
                    await _unitOfWork.SaveChangesAsync(transactionCt);
                }

                writtenVersion = task.Version;
                return task.Board.ProjectId;
            }

            // Column moves use history verification; same-column ordering retains version verification.
            Task<bool> VerifyMovementCommittedAsync(CancellationToken verificationCt)
                => recorded
                    ? _activityRecorder.IsRecordedAsync(activityId, verificationCt)
                    : _taskRepository.TaskVersionMatchesAsync(taskId, writtenVersion, verificationCt);

            var projectId = await _unitOfWork.ExecuteAsync(
                operation: MoveTaskWithActivityAsync,
                verifySucceeded: VerifyMovementCommittedAsync,
                ct: ct);

            var changeReason = BoardTaskChangeReasons.Moved;
            var notification = new BoardTasksChanged(
                ProjectId: projectId,
                BoardId: boardId,
                TaskId: taskId,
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

        private static void ValidateRequest(UpdateTaskPositionRequest request)
        {
            if (request.TargetColumnId == Guid.Empty)
                throw new ArgumentException("Target column ID is required.", nameof(request.TargetColumnId));

            if (request.Order < 1)
                throw new ArgumentException("Task order must be greater than or equal to 1.", nameof(request.Order));
        }
    }
}
