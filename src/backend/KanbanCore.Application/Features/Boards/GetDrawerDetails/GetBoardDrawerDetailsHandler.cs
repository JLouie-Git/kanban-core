using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;

namespace KanbanCore.Application.Features.Boards.GetDrawerDetails
{
    public sealed class GetBoardDrawerDetailsHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;

        public GetBoardDrawerDetailsHandler(
            IBoardRepository boardRepository,
            IProjectRepository projectRepository,
            ICurrentUser currentUser)
        {
            _boardRepository = boardRepository;
            _projectRepository = projectRepository;
            _currentUser = currentUser;
        }

        public async Task<GetBoardDrawerDetailsResponse> HandleAsync(
            Guid projectId,
            Guid boardId,
            CancellationToken ct)
        {
            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            var userId = _currentUser.UserId;
            await BoardAccessChecks.EnsureCanReadProjectAsync(
                _projectRepository, projectId, userId, "Board not found.", ct);

            var board = await _boardRepository.GetBoardDrawerDetailsForUserAsync(projectId, boardId, userId, ct);
            if (board is null)
                throw new NotFoundException("Board not found.");

            return new GetBoardDrawerDetailsResponse(
                board.Id,
                board.Name,
                board.Description,
                board.StartDate,
                board.EndDate,
                board.IsActive,
                board.IsFinished ? BoardStatus.Finished : BoardStatusCalculator.Calculate(board.StartDate, board.EndDate),
                board.CreatedAt,
                board.UpdatedAt,
                board.Version,
                board.FinishedAt);
        }
    }
}
