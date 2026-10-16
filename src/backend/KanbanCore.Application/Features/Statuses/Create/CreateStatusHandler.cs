using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Services;

namespace KanbanCore.Application.Features.Statuses.Create
{
    public sealed class CreateStatusHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IStatusRepository _statusRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;

        public CreateStatusHandler(
            IBoardRepository boardRepository,
            IStatusRepository statusRepository,
            ICurrentUser currentUser, IBoardChangeNotifier notifier)
        {
            _boardRepository = boardRepository;
            _statusRepository = statusRepository;
            _currentUser = currentUser;
            _notifier = notifier;
        }

        public async Task<CreateStatusResponse> HandleAsync(
            Guid boardId,
            CreateStatusRequest request,
            CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            var name = request.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Status name is required.", nameof(request.Name));

            var ownerId = _currentUser.UserId;
            var board = await _boardRepository.GetOwnedBoardWithStatusesAsync(boardId, ownerId, ct);
            if (board is null)
                throw new NotFoundException("Board not found.");

            if (!board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!board.IsActive)
                throw new ConflictException("Board is inactive.");

            var normalizedName = NameNormalizer.Normalize(name);
            if (board.Statuses.Any(status => status.NormalizedName == normalizedName))
                throw new ConflictException("Status name already exists.");

            var status = board.AddStatus(name, request.Outcome);

            await _statusRepository.AddAsync(status, ct);
            await _statusRepository.SaveChangesAsync(ct);

            var notification = new BoardStatusesChanged(
                ProjectId: board.ProjectId,
                BoardId: boardId,
                Reason: BoardStatusChangeReasons.Created);

            await _notifier.NotifyAsync(notification, CancellationToken.None);

            return new CreateStatusResponse(
                status.Id,
                status.BoardId,
                status.Name,
                status.Version,
                status.IsActive,
                status.Outcome,
                status.Order);
        }
    }
}
