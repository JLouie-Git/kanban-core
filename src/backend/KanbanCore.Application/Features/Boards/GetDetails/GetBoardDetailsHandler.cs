using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;

namespace KanbanCore.Application.Features.Boards.GetDetails
{
    public sealed class GetBoardDetailsHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;

        public GetBoardDetailsHandler(
            IBoardRepository boardRepository,
            IProjectRepository projectRepository,
            ICurrentUser currentUser)
        {
            _boardRepository = boardRepository;
            _projectRepository = projectRepository;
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
            var canAccessProject = await _projectRepository.CanAccessProjectAsync(projectId, userId, ct);
            if (!canAccessProject)
                throw new NotFoundException("Board not found.");

            var projectStatus = await _projectRepository.GetProjectStatusAsync(projectId, ct);
            if (!projectStatus.Exists)
                throw new NotFoundException("Board not found.");

            if (!projectStatus.IsActive)
            {
                var isOwner = await _projectRepository.IsProjectOwnerAsync(projectId, userId, ct);
                if (!isOwner)
                    throw new ConflictException("Project is inactive.");
            }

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
                board.IsCompleted ? BoardStatus.Completed : BoardStatusCalculator.Calculate(board.StartDate, board.EndDate),
                board.CreatedAt,
                board.UpdatedAt,
                board.DeactivatedAt,
                board.Version,
                board.CompletedAt);
        }
    }
}
