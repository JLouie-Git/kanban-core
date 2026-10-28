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
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            if (columnId == Guid.Empty)
                throw new ArgumentException("Column ID is required.", nameof(columnId));

            var userId = _currentUser.UserId;
            var activityId = Guid.NewGuid();

            // Reload authorization and historical context inside each transaction attempt.
            async Task<Column> ApplyColumnOperationAsync(CancellationToken transactionCt)
            {
                var column = await _columnRepository.GetOwnedColumnWithBoardAsync(columnId, userId, transactionCt);
                ColumnAccessChecks.EnsureColumnInActiveBoard(column, boardId);
                if (column.IsActive)
                    throw new ConflictException("Column must be inactive before it can be permanently deleted.");

                var hasTasks = await _columnRepository.ColumnHasTasksAsync(boardId, columnId, transactionCt);
                if (hasTasks)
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
