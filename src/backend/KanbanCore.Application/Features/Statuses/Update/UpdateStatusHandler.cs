using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Statuses.Update
{
    public sealed class UpdateStatusHandler
    {
        private readonly IStatusRepository _statusRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;

        public UpdateStatusHandler(
            IStatusRepository statusRepository,
            ICurrentUser currentUser,
            IBoardChangeNotifier notifier)
        {
            _statusRepository = statusRepository;
            _currentUser = currentUser;
            _notifier = notifier;
        }

        public async Task HandleAsync(
            Guid boardId,
            Guid statusId,
            UpdateStatusRequest request,
            CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            if (statusId == Guid.Empty)
                throw new ArgumentException("Status ID is required.", nameof(statusId));

            var name = request.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Status name is required.", nameof(request.Name));

            var userId = _currentUser.UserId;
            var status = await _statusRepository.GetOwnedStatusWithBoardAsync(statusId, userId, ct);
            if (status is null || status.BoardId != boardId)
                throw new NotFoundException("Status not found.");

            if (!status.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!status.Board.IsActive)
                throw new ConflictException("Board is inactive.");

            var isCompleted = request.IsCompleted ?? status.IsCompleted;
            if (status.Name == name && status.IsCompleted == isCompleted)
                throw new InvalidInputException("No changes detected.");

            var nameExists = await _statusRepository.StatusNameExistsAsync(status.BoardId, name, status.Id, ct);
            if (nameExists)
                throw new ConflictException("Status name already exists.");

            status.Rename(name);
            status.SetCompletionState(isCompleted);

            _statusRepository.SetOriginalXmin(status, request.Version);

            await _statusRepository.SaveChangesAsync(ct);

            var notification = new BoardStatusesChanged(
                ProjectId: status.Board.ProjectId,
                BoardId: boardId,
                Reason: BoardStatusChangeReasons.Updated);

            await _notifier.NotifyAsync(notification, CancellationToken.None);
        }
    }
}
