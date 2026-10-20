using KanbanCore.Application.Features.Statuses.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Statuses.ActiveState
{
    public sealed class UpdateStatusActiveStateHandler
    {
        private readonly IStatusRepository _repository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;

        public UpdateStatusActiveStateHandler(
            IStatusRepository repository,
            ICurrentUser currentUser,
            IBoardChangeNotifier notifier)
        {
            _repository = repository;
            _currentUser = currentUser;
            _notifier = notifier;
        }

        public async Task HandleAsync(
            Guid boardId,
            Guid statusId,
            UpdateStatusActiveStateRequest request,
            CancellationToken ct)
        {
            var status = await _repository.GetOwnedStatusWithBoardAsync(statusId, _currentUser.UserId, ct);
            StatusAccessChecks.EnsureStatusInActiveBoard(status, boardId);

            if (status.IsActive == request.IsActive)
                throw new ConflictException($"Status is already {(request.IsActive ? "active" : "inactive")}.");

            _repository.SetOriginalXmin(status, request.Version);
            status.SetActiveState(request.IsActive);
            await _repository.SaveChangesAsync(ct);

            var changeReason = request.IsActive
                ? BoardStatusChangeReasons.Reactivated
                : BoardStatusChangeReasons.Deactivated;
            var notification = new BoardStatusesChanged(
                ProjectId: status.Board.ProjectId,
                BoardId: boardId,
                Reason: changeReason);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
