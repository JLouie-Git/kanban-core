using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Boards.Deactivate
{
    public sealed class DeactivateBoardHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;

        public DeactivateBoardHandler(
            IBoardRepository boardRepository,
            IProjectRepository projectRepository,
            ICurrentUser currentUser)
        {
            _boardRepository = boardRepository;
            _projectRepository = projectRepository;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, Guid boardId, uint version, CancellationToken ct)
        {
            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            var userId = _currentUser.UserId;

            var project = await _projectRepository.GetByIdForOwnedProjectAsync(projectId, userId, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            if (!project.IsActive)
                throw new ConflictException("Project is inactive.");

            var board = await _boardRepository.GetByIdForProjectAsync(projectId, boardId, ct);
            if (board is null)
                throw new NotFoundException("Board not found.");

            if (!board.IsActive)
                throw new ConflictException("Board is inactive.");

            _boardRepository.SetOriginalXmin(board, version);

            board.Deactivate();

            await _boardRepository.SaveChangesAsync(ct);
        }
    }
}
