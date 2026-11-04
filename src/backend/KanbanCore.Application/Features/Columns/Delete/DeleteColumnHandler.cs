using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Columns.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Columns.Delete
{
    public sealed class DeleteColumnHandler
    {
        private readonly IColumnRepository _columnRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public DeleteColumnHandler(IColumnRepository columnRepository, ICurrentUser currentUser,
            IBoardChangeNotifier notifier,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _columnRepository = columnRepository;
            _currentUser = currentUser;
            _notifier = notifier;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
        }

        public async Task HandleAsync(Guid boardId, Guid columnId, uint version, CancellationToken ct)
        {
            ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");

            ValidationHelper.EnsureIdProvided(columnId, nameof(columnId), "Column");

            var userId = _currentUser.UserId;
            var activityId = Guid.NewGuid();

            // Reload authorization and historical context inside each transaction attempt.
            async Task<Column> ApplyColumnOperationAsync(CancellationToken transactionCt)
            {
                var context = await _columnRepository.GetColumnDeletionContextAsync(columnId, userId, transactionCt);
                ColumnAccessChecks.EnsureColumnExists(context);
                var column = context.Column;
                ColumnAccessChecks.EnsureColumnInActiveBoard(column, boardId);
                if (column.IsActive)
                    throw new ConflictException("Column must be inactive before it can be permanently deleted.");

                if (context.HasTasks)
                    throw new ConflictException("Column contains tasks.");

                await _columnRepository.DeleteAndCompactAsync(column, version, transactionCt);
                _activityRecorder.Record(ColumnActivity.Create(column, column.Board, ActivityEventType.ColumnDeleted, userId, activityId));
                await _columnRepository.SaveChangesAsync(transactionCt);
                return column;
            }

            // Verify the exact history record after a lost commit acknowledgement.
            Task<bool> VerifyColumnOperationCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var column = await _unitOfWork.ExecuteAsync(
                operation: ApplyColumnOperationAsync,
                verifySucceeded: VerifyColumnOperationCommittedAsync,
                ct: ct);

            var notification = new BoardColumnsChanged(
                ProjectId: column.Board.ProjectId,
                BoardId: boardId,
                Reason: BoardColumnChangeReasons.Deleted);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
