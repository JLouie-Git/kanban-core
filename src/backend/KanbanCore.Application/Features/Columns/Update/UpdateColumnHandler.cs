using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Columns.Update
{
    public sealed class UpdateColumnHandler
    {
        private readonly IColumnRepository _columnRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;

        public UpdateColumnHandler(IColumnRepository columnRepository, ICurrentUser currentUser,
            IBoardChangeNotifier notifier)
        {
            _columnRepository = columnRepository;
            _currentUser = currentUser;
            _notifier = notifier;
        }

        public async Task HandleAsync(Guid boardId, Guid columnId, UpdateColumnRequest request, CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            if (columnId == Guid.Empty)
                throw new ArgumentException("Column ID is required.", nameof(columnId));

            var name = request.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Column name is required.", nameof(request.Name));

            var userId = _currentUser.UserId;
            var column = await _columnRepository.GetOwnedColumnWithBoardAsync(columnId, userId, ct);
            if (column is null)
                throw new NotFoundException("Column not found.");

            if (column.BoardId != boardId)
                throw new NotFoundException("Column not found.");

            if (!column.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!column.Board.IsActive)
                throw new ConflictException("Board is inactive.");

            if (column.Name == name)
                throw new InvalidInputException("No changes detected.");

            var nameExists = await _columnRepository.ColumnNameExistsAsync(column.BoardId, name, column.Id, ct);
            if (nameExists)
                throw new ConflictException("Column name already exists.");

            column.Rename(name);

            _columnRepository.SetOriginalXmin(column, request.Version);

            await _columnRepository.SaveChangesAsync(ct);

            var notification = new BoardColumnsChanged(
                ProjectId: column.Board.ProjectId,
                BoardId: boardId,
                Reason: BoardColumnChangeReasons.Updated);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
