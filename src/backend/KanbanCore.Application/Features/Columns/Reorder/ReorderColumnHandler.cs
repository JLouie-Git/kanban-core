using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Columns.Reorder
{
    public sealed class ReorderColumnHandler
    {
        private readonly IColumnRepository _columnRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;

        public ReorderColumnHandler(IColumnRepository columnRepository, ICurrentUser currentUser,
            IBoardChangeNotifier notifier)
        {
            _columnRepository = columnRepository;
            _currentUser = currentUser;
            _notifier = notifier;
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
            var column = await _columnRepository.GetOwnedColumnWithBoardAsync(columnId, userId, ct);
            if (column is null || column.BoardId != boardId)
                throw new NotFoundException("Column not found.");

            if (!column.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!column.Board.IsActive)
                throw new ConflictException("Board is inactive.");

            try
            {
                await _columnRepository.ReorderAsync(column, request.Order, request.Version, ct);
            }
            catch (ColumnOrderAllocationException)
            {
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
