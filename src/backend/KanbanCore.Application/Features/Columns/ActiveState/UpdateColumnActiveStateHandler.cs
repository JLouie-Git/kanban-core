using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Columns.ActiveState
{
    public sealed class UpdateColumnActiveStateHandler
    {
        private readonly IColumnRepository _repository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;

        public UpdateColumnActiveStateHandler(IColumnRepository repository, ICurrentUser currentUser,
            IBoardChangeNotifier notifier)
        {
            _repository = repository;
            _currentUser = currentUser;
            _notifier = notifier;
        }

        public async Task HandleAsync(Guid boardId, Guid columnId, UpdateColumnActiveStateRequest request, CancellationToken ct)
        {
            var column = await _repository.GetOwnedColumnWithBoardAsync(columnId, _currentUser.UserId, ct);
            if (column is null || column.BoardId != boardId)
                throw new NotFoundException("Column not found.");
            if (!column.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");
            if (!column.Board.IsActive)
                throw new ConflictException("Board is inactive.");
            if (column.IsActive == request.IsActive)
                throw new ConflictException($"Column is already {(request.IsActive ? "active" : "inactive")}.");

            _repository.SetOriginalXmin(column, request.Version);
            column.SetActiveState(request.IsActive);
            await _repository.SaveChangesAsync(ct);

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
