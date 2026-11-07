using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Columns.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;

namespace KanbanCore.Application.Features.Columns.Create
{
    public sealed class CreateColumnHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IColumnRepository _columnRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public CreateColumnHandler(
            IBoardRepository boardRepository,
            IColumnRepository columnRepository,
            ICurrentUser currentUser,
            IBoardChangeNotifier notifier,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _boardRepository = boardRepository;
            _columnRepository = columnRepository;
            _currentUser = currentUser;
            _notifier = notifier;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
        }

        public async Task<CreateColumnResponse> HandleAsync(
            Guid boardId,
            CreateColumnRequest request,
            CancellationToken ct)
        {
            ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");

            var name = request.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Column name is required.", nameof(request.Name));

            try {
                for (var attempt = 0; attempt < Constants.MaxColumnCreateAttempts; attempt++) {
                    try {
                        return await TryCreateAsync(boardId, name, ct);
                    } catch (ColumnOrderAllocationException) when (attempt < Constants.MaxColumnCreateAttempts - 1) {
                        // Retry with a fresh board snapshot so order can be recalculated.
                    }
                }
            } catch (ColumnOrderAllocationException) {
                throw new ConcurrencyException("Column order was modified by another user.");
            }

            throw new InvalidOperationException("Column creation retry loop exited unexpectedly.");
        }

        private async Task<CreateColumnResponse> TryCreateAsync(
            Guid boardId,
            string name,
            CancellationToken ct)
        {
            var ownerId = _currentUser.UserId;
            var activityId = Guid.NewGuid();

            // Reload the board and recheck access on every allocation or transaction retry.
            async Task<(Column Column, Board Board)> CreateColumnWithActivityAsync(CancellationToken transactionCt)
            {
                var board = await _boardRepository.GetOwnedBoardWithColumnsAsync(boardId, ownerId, transactionCt);
                ColumnAccessChecks.EnsureActiveBoard(board);

                var normalizedName = NameNormalizer.Normalize(name);
                if (board.Columns.Any(c => c.NormalizedName == normalizedName))
                    throw new ConflictException("Column name already exists.");

                var column = board.AddColumn(name);

                await _columnRepository.AddAsync(column, transactionCt);
                _activityRecorder.Record(ColumnActivity.Create(column, board, ActivityEventType.ColumnCreated, ownerId, activityId));
                await _columnRepository.SaveChangesAsync(transactionCt);
                return (column, board);
            }

            // The history record proves the column and its creation activity committed together.
            Task<bool> VerifyColumnCreatedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var (column, board) = await _unitOfWork.ExecuteAsync(
                operation: CreateColumnWithActivityAsync,
                verifySucceeded: VerifyColumnCreatedAsync,
                ct: ct);

            var notification = new BoardColumnsChanged(
                ProjectId: board.ProjectId,
                BoardId: boardId,
                Reason: BoardColumnChangeReasons.Created);

            await _notifier.NotifyAsync(notification, CancellationToken.None);

            return new CreateColumnResponse(
                column.Id,
                column.BoardId,
                column.Name,
                column.Order,
                column.Version);
        }
    }
}
