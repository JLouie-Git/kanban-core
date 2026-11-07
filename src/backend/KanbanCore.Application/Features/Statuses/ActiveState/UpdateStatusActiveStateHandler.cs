using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Application.Features.Statuses.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Statuses.ActiveState
{
    public sealed class UpdateStatusActiveStateHandler
    {
        private readonly IStatusRepository _repository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public UpdateStatusActiveStateHandler(
            IStatusRepository repository,
            ICurrentUser currentUser,
            IBoardChangeNotifier notifier,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _repository = repository;
            _currentUser = currentUser;
            _notifier = notifier;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
        }

        public async Task HandleAsync(
            Guid boardId,
            Guid statusId,
            UpdateStatusActiveStateRequest request,
            CancellationToken ct)
        {
            var userId = _currentUser.UserId;
            var activityId = Guid.NewGuid();

            // Reload access and context on each transaction attempt.
            async Task<Status> ApplyStatusOperationAsync(CancellationToken transactionCt)
            {
                var status = await _repository.GetOwnedStatusWithBoardAsync(statusId, userId, transactionCt);
                StatusAccessChecks.EnsureStatusInActiveBoard(status, boardId);

                if (status.IsActive == request.IsActive)
                    throw new ConflictException($"Status is already {(request.IsActive ? "active" : "inactive")}.");

                _repository.SetOriginalXmin(status, request.Version);
                status.SetActiveState(request.IsActive);
                var changes = new[] {
                    new ActivityFieldChangeRequest(ActivityFieldNames.Common.IsActive,
                        (!request.IsActive).ToString(), request.IsActive.ToString())
                };
                var eventType = request.IsActive ? ActivityEventType.StatusRestored : ActivityEventType.StatusDeactivated;
                _activityRecorder.Record(StatusActivity.Create(status, status.Board, eventType, userId, activityId, changes));
                await _repository.SaveChangesAsync(transactionCt);
                return status;
            }

            // Verify the exact activity after an uncertain commit.
            Task<bool> VerifyStatusOperationCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var status = await _unitOfWork.ExecuteAsync(
                operation: ApplyStatusOperationAsync,
                verifySucceeded: VerifyStatusOperationCommittedAsync,
                ct: ct);
            var changeReason = request.IsActive
                ? BoardStatusChangeReasons.Reactivated
                : BoardStatusChangeReasons.Deactivated;
            var notification = new BoardStatusesChanged(
                ProjectId: status.Board.ProjectId,
                BoardId: boardId,
                Reason: changeReason);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
