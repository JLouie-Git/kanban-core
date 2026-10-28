using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Application.Features.Statuses.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Statuses.Delete
{
    public sealed class DeleteStatusHandler
    {
        private readonly IStatusRepository _statusRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public DeleteStatusHandler(IStatusRepository statusRepository, ICurrentUser currentUser, IBoardChangeNotifier notifier,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _statusRepository = statusRepository;
            _currentUser = currentUser;
            _notifier = notifier;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
        }

        public async Task HandleAsync(Guid boardId, Guid statusId, uint version, CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            if (statusId == Guid.Empty)
                throw new ArgumentException("Status ID is required.", nameof(statusId));

            var userId = _currentUser.UserId;
            var activityId = Guid.NewGuid();

            // Reload access and context on each transaction attempt.
            async Task<Status> ApplyStatusOperationAsync(CancellationToken transactionCt)
            {
                var status = await _statusRepository.GetOwnedStatusWithBoardAsync(statusId, userId, transactionCt);
                StatusAccessChecks.EnsureStatusInActiveBoard(status, boardId);
                if (status.IsActive)
                    throw new ConflictException("Status must be inactive before it can be permanently deleted.");

                var hasTasks = await _statusRepository.StatusHasTasksAsync(boardId, statusId, transactionCt);
                if (hasTasks)
                    throw new ConflictException("Status is used by tasks.");

                _statusRepository.SetOriginalXmin(status, version);
                _statusRepository.Remove(status);
                _activityRecorder.Record(StatusActivity.Create(status, status.Board, ActivityEventType.StatusDeleted, userId, activityId));
                await _statusRepository.SaveChangesAsync(transactionCt);
                return status;
            }

            // Verify the exact activity after an uncertain commit.
            Task<bool> VerifyStatusOperationCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var status = await _unitOfWork.ExecuteAsync(
                operation: ApplyStatusOperationAsync,
                verifySucceeded: VerifyStatusOperationCommittedAsync,
                ct: ct);
            var notification = new BoardStatusesChanged(
                ProjectId: status.Board.ProjectId,
                BoardId: boardId,
                Reason: BoardStatusChangeReasons.Deleted);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
