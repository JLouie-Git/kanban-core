using KanbanCore.Application.Features.Columns.Common;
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
            ColumnAccessChecks.EnsureColumnInActiveBoard(column, boardId);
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
