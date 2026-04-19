using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Boards.GetDetails
{
    public sealed class GetBoardDetailsHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly ICurrentUser _currentUser;

        public GetBoardDetailsHandler(IBoardRepository boardRepository, ICurrentUser currentUser)
        {
            _boardRepository = boardRepository;
            _currentUser = currentUser;
        }

        public async Task<GetBoardDetailsResponse> HandleAsync(
            Guid projectId,
            Guid boardId,
            CancellationToken ct)
        {
            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            var userId = _currentUser.UserId;
            var board = await _boardRepository.GetBoardDetailsForUserAsync(projectId, boardId, userId, ct);

            if (board is null)
                throw new NotFoundException("Board not found.");

            return new GetBoardDetailsResponse(
                board.Id,
                board.ProjectId,
                board.Name,
                board.Description,
                board.StartDate,
                board.EndDate,
                board.IsActive,
                board.GetStatus(),
                board.CreatedAt,
                board.UpdatedAt,
                board.DeactivatedAt,
                board.Version);
        }
    }
}
