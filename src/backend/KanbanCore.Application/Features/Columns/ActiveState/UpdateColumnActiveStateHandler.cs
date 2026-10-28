using KanbanCore.Application.Features.Columns.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Columns.ActiveState
{
    public sealed class UpdateColumnActiveStateHandler
    {
        private readonly IColumnRepository _repository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public UpdateColumnActiveStateHandler(IColumnRepository repository, ICurrentUser currentUser,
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

        public async Task HandleAsync(Guid boardId, Guid columnId, UpdateColumnActiveStateRequest request, CancellationToken ct)
        {
            var userId = _currentUser.UserId;
            var activityId = Guid.NewGuid();

            // Reload authorization and historical context inside each transaction attempt.
            async Task<Column> ApplyColumnOperationAsync(CancellationToken transactionCt)
            {
                var column = await _repository.GetOwnedColumnWithBoardAsync(columnId, userId, transactionCt);
                ColumnAccessChecks.EnsureColumnInActiveBoard(column, boardId);
                if (column.IsActive == request.IsActive)
                    throw new ConflictException($"Column is already {(request.IsActive ? "active" : "inactive")}.");

                _repository.SetOriginalXmin(column, request.Version);
                var changes = new[] { new ActivityFieldChangeRequest(ActivityFieldNames.Common.IsActive,
                    column.IsActive.ToString(), request.IsActive.ToString()) };
                column.SetActiveState(request.IsActive);
                var eventType = request.IsActive ? ActivityEventType.ColumnRestored : ActivityEventType.ColumnDeactivated;
                _activityRecorder.Record(ColumnActivity.Create(column, column.Board, eventType, userId, activityId, changes));
                await _repository.SaveChangesAsync(transactionCt);
                return column;
            }

            // Verify the exact history record after a lost commit acknowledgement.
            Task<bool> VerifyColumnOperationCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var column = await _unitOfWork.ExecuteAsync(
                operation: ApplyColumnOperationAsync,
                verifySucceeded: VerifyColumnOperationCommittedAsync,
                ct: ct);

            var changeReason = request.IsActive
                ? BoardColumnChangeReasons.Restored
                : BoardColumnChangeReasons.Deleted;
            var notification = new BoardColumnsChanged(
                ProjectId: column.Board.ProjectId,
                BoardId: boardId,
                Reason: changeReason);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
