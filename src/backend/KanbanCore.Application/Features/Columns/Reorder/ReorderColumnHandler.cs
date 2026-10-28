using System.Globalization;
using System.Text.Json;
using KanbanCore.Application.Features.Columns.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Columns.Reorder
{
    public sealed class ReorderColumnHandler
    {
        private readonly IColumnRepository _columnRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public ReorderColumnHandler(IColumnRepository columnRepository, ICurrentUser currentUser,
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

        public async Task HandleAsync(Guid boardId, Guid columnId, ReorderColumnRequest request, CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            if (columnId == Guid.Empty)
                throw new ArgumentException("Column ID is required.", nameof(columnId));

            if (request.Order < 1)
                throw new ArgumentException("Order must be greater than or equal to 1.", nameof(request.Order));

            var userId = _currentUser.UserId;
            var activityId = Guid.NewGuid();

            // The repository shifts positions; only the intended move becomes an activity.
            async Task<Column> ReorderColumnWithActivityAsync(CancellationToken transactionCt)
            {
                var column = await _columnRepository.GetOwnedColumnWithBoardAsync(columnId, userId, transactionCt);
                ColumnAccessChecks.EnsureColumnInActiveBoard(column, boardId);
                var result = await _columnRepository.ReorderAsync(column, request.Order, request.Version, transactionCt);
                if (result is not null) {
                    var changes = new ActivityFieldChangeRequest[] {
                        new(ActivityFieldNames.Column.Order,
                            result.PreviousOrder.ToString(CultureInfo.InvariantCulture),
                            result.NewOrder.ToString(CultureInfo.InvariantCulture)),
                        new(ActivityFieldNames.Column.ColumnOrder,
                            JsonSerializer.Serialize(result.PreviousColumns),
                            JsonSerializer.Serialize(result.NewColumns))
                    };
                    _activityRecorder.Record(ColumnActivity.Create(column, column.Board,
                        ActivityEventType.ColumnReordered, userId, activityId, changes));
                    await _columnRepository.SaveChangesAsync(transactionCt);
                }
                return column;
            }

            // Use the exact activity, independent of subsequent column or access changes.
            Task<bool> VerifyColumnReorderedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            Column column;
            try {
                column = await _unitOfWork.ExecuteAsync(
                    operation: ReorderColumnWithActivityAsync,
                    verifySucceeded: VerifyColumnReorderedAsync,
                    ct: ct);
            } catch (ColumnOrderAllocationException) {
                throw new ConcurrencyException("Column order was modified by another user.");
            }

            var notification = new BoardColumnsChanged(
                ProjectId: column.Board.ProjectId,
                BoardId: boardId,
                Reason: BoardColumnChangeReasons.Reordered);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
