using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Boards.Create
{
    public sealed class CreateBoardHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;

        public CreateBoardHandler(
            IBoardRepository boardRepository,
            IProjectRepository projectRepository,
            ICurrentUser currentUser)
        {
            _boardRepository = boardRepository;
            _projectRepository = projectRepository;
            _currentUser = currentUser;
        }

        public async Task<CreateBoardResponse> HandleAsync(
            Guid projectId,
            CreateBoardRequest request,
            CancellationToken ct)
        {
            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var ownerId = _currentUser.UserId;
            var name = request.Name?.Trim();
            var description = request.Description?.Trim();

            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Board name is required.", nameof(request.Name));

            var project = await _projectRepository.GetByIdForOwnedProjectAsync(projectId, ownerId, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            if (!project.IsActive)
                throw new ConflictException("Project is inactive.");

            var nameExists = await _boardRepository.BoardNameExistsAsync(projectId, name, ct);
            if (nameExists)
                throw new ConflictException("Board name already exists.");

            EnsureBoardStartDateIsWithinLeeway(request.StartDate);

            var board = new Board(projectId, name, description, request.StartDate, request.EndDate);

            await _boardRepository.AddAsync(board, ct);
            await _boardRepository.SaveChangesAsync(ct);

            return new CreateBoardResponse(
                board.Id,
                board.ProjectId,
                board.Name,
                board.Description,
                board.StartDate,
                board.EndDate);
        }

        private static void EnsureBoardStartDateIsWithinLeeway(DateTime? startDate)
        {
            var oldestAllowedStartDate = DateTime.UtcNow.Date.AddMonths(-1);

            if (startDate.HasValue && startDate.Value.Date < oldestAllowedStartDate)
                throw new ArgumentException("StartDate cannot be more than one month before today.", nameof(CreateBoardRequest.StartDate));
        }
    }
}
