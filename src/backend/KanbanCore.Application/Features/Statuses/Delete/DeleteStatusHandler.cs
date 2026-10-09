using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Statuses.Delete
{
    public sealed class DeleteStatusHandler
    {
        private readonly IStatusRepository _statusRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;

        public DeleteStatusHandler(IStatusRepository statusRepository, ICurrentUser currentUser, IBoardChangeNotifier notifier)
        {
            _statusRepository = statusRepository;
            _currentUser = currentUser;
            _notifier = notifier;
        }

        public async Task HandleAsync(Guid boardId, Guid statusId, uint version, CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            if (statusId == Guid.Empty)
                throw new ArgumentException("Status ID is required.", nameof(statusId));

            var userId = _currentUser.UserId;
            var status = await _statusRepository.GetOwnedStatusWithBoardAsync(statusId, userId, ct);
            if (status is null || status.BoardId != boardId)
                throw new NotFoundException("Status not found.");

            if (!status.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!status.Board.IsActive)
                throw new ConflictException("Board is inactive.");
            if (status.IsActive)
                throw new ConflictException("Status must be inactive before it can be permanently deleted.");

            var hasTasks = await _statusRepository.StatusHasTasksAsync(boardId, statusId, ct);
            if (hasTasks)
                throw new ConflictException("Status is used by tasks.");

            await _statusRepository.DeleteAsync(status, version, ct);

            var notification = new BoardStatusesChanged(
                ProjectId: status.Board.ProjectId,
                BoardId: boardId,
                Reason: BoardStatusChangeReasons.Deleted);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
