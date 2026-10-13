using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;

namespace KanbanCore.Application.Features.Boards.GetProjectList
{
    public sealed class GetProjectBoardsHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;

        public GetProjectBoardsHandler(
            IBoardRepository boardRepository,
            IProjectRepository projectRepository,
            ICurrentUser currentUser)
        {
            _boardRepository = boardRepository;
            _projectRepository = projectRepository;
            _currentUser = currentUser;
        }

        public async Task<PagedResponse<GetProjectBoardListItemResponse>> HandleAsync(
            Guid projectId,
            PaginationRequest pagination,
            CancellationToken ct)
        {
            PaginationValidator.Validate(pagination);

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var userId = _currentUser.UserId;
            var canAccessProject = await _projectRepository.CanAccessProjectAsync(projectId, userId, ct);
            if (!canAccessProject)
                throw new NotFoundException("Project not found.");

            var projectStatus = await _projectRepository.GetProjectStatusAsync(projectId, ct);
            if (!projectStatus.Exists)
                throw new NotFoundException("Project not found.");

            if (!projectStatus.IsActive)
            {
                var isOwner = await _projectRepository.IsProjectOwnerAsync(projectId, userId, ct);
                if (!isOwner)
                    throw new ConflictException("Project is inactive.");
            }

            var boards = await _boardRepository.GetProjectBoardListForUserAsync(
                projectId,
                userId,
                pagination.Page,
                pagination.PageSize,
                ct);

            var items = boards.Items
                .Select(board => new GetProjectBoardListItemResponse(
                    board.Id,
                    board.Name,
                    board.StartDate,
                    board.EndDate,
                    board.IsCompleted ? BoardStatus.Completed : BoardStatusCalculator.Calculate(board.StartDate, board.EndDate),
                    board.IsActive,
                    board.TaskCount,
                    board.CompletedAt))
                .ToList();

            return new PagedResponse<GetProjectBoardListItemResponse>(
                items,
                boards.Page,
                boards.PageSize,
                boards.TotalCount,
                boards.TotalPages);
        }
    }
}
