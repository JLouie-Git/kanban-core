using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;

namespace KanbanCore.Application.Features.Boards.GetList
{
    public sealed class GetBoardsHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;

        public GetBoardsHandler(
            IBoardRepository boardRepository,
            IProjectRepository projectRepository,
            ICurrentUser currentUser)
        {
            _boardRepository = boardRepository;
            _projectRepository = projectRepository;
            _currentUser = currentUser;
        }

        public async Task<PagedResponse<GetBoardListItemResponse>> HandleAsync(
            Guid projectId,
            PaginationRequest pagination,
            CancellationToken ct)
        {
            PaginationValidator.Validate(pagination);

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var requestor = _currentUser.UserId;
            var canAccessProject = await _projectRepository.CanAccessProjectAsync(projectId, requestor, ct);
            if (!canAccessProject)
                throw new NotFoundException("Project not found.");

            var projectStatus = await _projectRepository.GetProjectStatusAsync(projectId, ct);
            if (!projectStatus.Exists)
                throw new NotFoundException("Project not found.");

            if (!projectStatus.IsActive)
            {
                var isOwner = await _projectRepository.IsProjectOwnerAsync(projectId, requestor, ct);
                if (!isOwner)
                    throw new ConflictException("Project is inactive.");
            }

            var boards = await _boardRepository.GetBoardsForUserAsync(
                projectId,
                requestor,
                pagination.Page,
                pagination.PageSize,
                ct);

            var items = boards.Items
                .Select(board => new GetBoardListItemResponse(
                    board.Id,
                    board.Name,
                    board.StartDate,
                    board.EndDate,
                    board.IsCompleted ? BoardStatus.Completed : BoardStatusCalculator.Calculate(board.StartDate, board.EndDate),
                    board.IsActive,
                    board.TaskCount,
                    board.CompletedAt))
                .ToList();

            return new PagedResponse<GetBoardListItemResponse>(
                items,
                boards.Page,
                boards.PageSize,
                boards.TotalCount,
                boards.TotalPages);
        }

    }
}
