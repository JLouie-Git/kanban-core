using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Statuses.GetList
{
    public sealed class GetStatusesHandler
    {
        private readonly IStatusRepository _statusRepository;
        private readonly ICurrentUser _currentUser;

        public GetStatusesHandler(
            IStatusRepository statusRepository,
            ICurrentUser currentUser)
        {
            _statusRepository = statusRepository;
            _currentUser = currentUser;
        }

        public async Task<IReadOnlyList<GetStatusListItemResponse>> HandleAsync(
            Guid boardId,
            CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            var statuses = await _statusRepository.GetStatusesForBoardForUserAsync(
                boardId,
                _currentUser.UserId,
                ct);

            if (statuses is null)
                throw new NotFoundException("Board not found.");

            return statuses
                .Select(status => new GetStatusListItemResponse(
                    status.Id,
                    status.BoardId,
                    status.Name,
                    status.Version))
                .ToList();
        }
    }
}
