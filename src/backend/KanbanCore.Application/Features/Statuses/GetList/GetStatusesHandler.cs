using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Statuses.GetList
{
    public sealed class GetStatusesHandler
    {
        private readonly IBoardReadAccessService _boardReadAccessService;
        private readonly IStatusRepository _statusRepository;
        private readonly ICurrentUser _currentUser;

        public GetStatusesHandler(
            IBoardReadAccessService boardReadAccessService,
            IStatusRepository statusRepository,
            ICurrentUser currentUser)
        {
            _boardReadAccessService = boardReadAccessService;
            _statusRepository = statusRepository;
            _currentUser = currentUser;
        }

        public async Task<IReadOnlyList<GetStatusListItemResponse>> HandleAsync(
            Guid boardId,
            CancellationToken ct)
        {
            ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");

            await _boardReadAccessService.EnsureCanReadBoardAsync(
                boardId,
                _currentUser.UserId,
                "Board not found.",
                ct);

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
                    status.Version,
                    status.IsActive,
                    status.Outcome,
                    status.Order))
                .ToList();
        }
    }
}
