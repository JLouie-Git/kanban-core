using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Services;

namespace KanbanCore.Application.Features.Boards.GetList
{
    public sealed class GetBoardsHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly ICurrentUser _currentUser;

        public GetBoardsHandler(IBoardRepository boardRepository, ICurrentUser currentUser)
        {
            _boardRepository = boardRepository;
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

            var boards = await _boardRepository.GetBoardsForUserAsync(
                projectId,
                _currentUser.UserId,
                pagination.Page,
                pagination.PageSize,
                ct);

            var items = boards.Items
                .Select(board => new GetBoardListItemResponse(
                    board.Id,
                    board.Name,
                    board.StartDate,
                    board.EndDate,
                    BoardStatusCalculator.Calculate(board.StartDate, board.EndDate),
                    board.IsActive))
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
