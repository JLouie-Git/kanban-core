using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Boards.Update
{
    public sealed class UpdateBoardHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;

        public UpdateBoardHandler(
            IBoardRepository boardRepository,
            IProjectRepository projectRepository,
            ICurrentUser currentUser)
        {
            _boardRepository = boardRepository;
            _projectRepository = projectRepository;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(
            Guid projectId,
            Guid boardId,
            UpdateBoardRequest request,
            CancellationToken ct)
        {
            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            var userId = _currentUser.UserId;
            var name = request.Name?.Trim();
            var description = request.Description?.Trim();

            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Board name is required.", nameof(request.Name));

            var project = await _projectRepository.GetByIdForOwnedProjectAsync(projectId, userId, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            if (!project.IsActive)
                throw new ConflictException("Project is inactive.");

            var board = await _boardRepository.GetByIdForProjectAsync(projectId, boardId, ct);
            if (board is null)
                throw new NotFoundException("Board not found.");

            EnsureBoardStartDateIsNotNewlyOutsideLeeway(board, request.StartDate);

            if (HasNoChanges(board, name, description, request.StartDate, request.EndDate))
                throw new InvalidInputException("No changes detected.");

            var nameExists = await _boardRepository.BoardNameExistsAsync(projectId, name, boardId, ct);
            if (nameExists)
                throw new ConflictException("Board name already exists.");

            _boardRepository.SetOriginalXmin(board, request.Version);

            board.UpdateInfo(name, description, request.StartDate, request.EndDate);

            await _boardRepository.SaveChangesAsync(ct);
        }

        private static bool HasNoChanges(
            Board board,
            string name,
            string? description,
            DateTime? startDate,
            DateTime? endDate)
        {
            return board.Name == name &&
                board.Description == description &&
                board.StartDate == startDate &&
                board.EndDate == endDate;
        }

        private static void EnsureBoardStartDateIsNotNewlyOutsideLeeway(Board board, DateTime? startDate)
        {
            var oldestAllowedStartDate = DateTime.UtcNow.Date.AddMonths(-1);

            if (IsNewDateOutsideLeeway(startDate, board.StartDate, oldestAllowedStartDate))
                throw new ArgumentException("StartDate cannot be more than one month before today.", nameof(UpdateBoardRequest.StartDate));
        }

        private static bool IsNewDateOutsideLeeway(DateTime? requestedDate, DateTime? currentDate, DateTime oldestAllowedDate)
        {
            if (!requestedDate.HasValue || requestedDate.Value.Date >= oldestAllowedDate)
                return false;

            return !currentDate.HasValue || requestedDate.Value.Date != currentDate.Value.Date;
        }
    }
}
