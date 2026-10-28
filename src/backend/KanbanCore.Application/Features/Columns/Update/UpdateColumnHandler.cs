using KanbanCore.Application.Features.Columns.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Columns.Update
{
    public sealed class UpdateColumnHandler
    {
        private readonly IColumnRepository _columnRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public UpdateColumnHandler(
            IColumnRepository columnRepository,
            ICurrentUser currentUser,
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

        public async Task HandleAsync(
            Guid boardId,
            Guid columnId,
            UpdateColumnRequest request,
            CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            if (columnId == Guid.Empty)
                throw new ArgumentException("Column ID is required.", nameof(columnId));

            var name = request.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Column name is required.", nameof(request.Name));

            var userId = _currentUser.UserId;
            var activityId = Guid.NewGuid();

            // Reload authorization and historical context inside each transaction attempt.
            async Task<Column> ApplyColumnOperationAsync(CancellationToken transactionCt)
            {
                var column = await _columnRepository.GetOwnedColumnWithBoardAsync(columnId, userId, transactionCt);
                ColumnAccessChecks.EnsureColumnInActiveBoard(column, boardId);

                if (column.Name == name)
                    throw new InvalidInputException("No changes detected.");

                var nameExists = await _columnRepository.ColumnNameExistsAsync(column.BoardId, name, column.Id, transactionCt);
                if (nameExists)
                    throw new ConflictException("Column name already exists.");

                var changes = new[] { new ActivityFieldChangeRequest(ActivityFieldNames.Column.Name, column.Name, name) };
                column.Rename(name);

                _columnRepository.SetOriginalXmin(column, request.Version);

                _activityRecorder.Record(ColumnActivity.Create(column, column.Board, ActivityEventType.ColumnUpdated, userId, activityId, changes));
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
                Reason: BoardColumnChangeReasons.Updated);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
