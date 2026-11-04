using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Tasks.Delete
{
    public sealed class DeleteTaskHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly ITaskRepository _taskRepository;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public DeleteTaskHandler(
            ICurrentUser currentUser,
            ITaskRepository taskRepository,
            IBoardChangeNotifier notifier,
            IKanbanUnitOfWork unitOfWork)
        {
            _currentUser = currentUser;
            _notifier = notifier;
            _taskRepository = taskRepository;
            _unitOfWork = unitOfWork;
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

            // Reload authorization and eligibility inside every transaction attempt.
            async Task<Guid> DeleteTaskAsync(CancellationToken transactionCt)
            {
                var context = await _taskRepository.GetTaskForDeletionAsync(
                    boardId,
                    taskId,
                    userId,
                    transactionCt);

                if (context is null)
                    throw new NotFoundException("Task not found.");

                var task = context.Task;
                TaskAccessChecks.EnsureTaskInActiveBoard(task);

                if (task.IsActive)
                    throw new ConflictException("Task must be inactive before it can be permanently deleted.");

                if (context.HasComments)
                    throw new ConflictException("Tasks with comments or replies cannot be permanently deleted.");

                if (context.HasSignificantActivity)
                    throw new ConflictException("Tasks with significant activity history cannot be permanently deleted.");

                await _taskRepository.DeleteAndCompactAsync(task, version, transactionCt);
                return task.Board.ProjectId;
            }

            // Verify committed deletion after a lost commit acknowledgement.
            async Task<bool> VerifyTaskDeletedAsync(CancellationToken verificationCt)
                => !await _taskRepository.TaskExistsAsync(taskId, verificationCt);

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
