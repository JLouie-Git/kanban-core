using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Columns.Delete
{
    public sealed class DeleteColumnHandler
    {
        private readonly IColumnRepository _columnRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;

        public DeleteColumnHandler(IColumnRepository columnRepository, ICurrentUser currentUser,
            IBoardChangeNotifier notifier)
        {
            _columnRepository = columnRepository;
            _currentUser = currentUser;
            _notifier = notifier;
        }

        public async Task HandleAsync(Guid boardId, Guid columnId, uint version, CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            if (columnId == Guid.Empty)
                throw new ArgumentException("Column ID is required.", nameof(columnId));

            var userId = _currentUser.UserId;
            var column = await _columnRepository.GetOwnedColumnWithBoardAsync(columnId, userId, ct);
            if (column is null || column.BoardId != boardId)
                throw new NotFoundException("Column not found.");

            if (!column.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!column.Board.IsActive)
                throw new ConflictException("Board is inactive.");
            if (column.IsActive)
                throw new ConflictException("Column must be inactive before it can be permanently deleted.");

            var hasTasks = await _columnRepository.ColumnHasTasksAsync(boardId, columnId, ct);
            if (hasTasks)
                throw new ConflictException("Column contains tasks.");

            await _columnRepository.DeleteAndCompactAsync(column, version, ct);

            var notification = new BoardColumnsChanged(
                ProjectId: column.Board.ProjectId,
                BoardId: boardId,
                Reason: BoardColumnChangeReasons.Deleted);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
