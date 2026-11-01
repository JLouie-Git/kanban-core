using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Columns.GetList
{
    public sealed class GetColumnsHandler
    {
        private readonly IBoardReadAccessService _boardReadAccessService;
        private readonly IColumnRepository _columnRepository;
        private readonly ICurrentUser _currentUser;

        public GetColumnsHandler(
            IBoardReadAccessService boardReadAccessService,
            IColumnRepository columnRepository,
            ICurrentUser currentUser)
        {
            _boardReadAccessService = boardReadAccessService;
            _columnRepository = columnRepository;
            _currentUser = currentUser;
        }

        public async Task<IReadOnlyList<GetColumnListItemResponse>> HandleAsync(
            Guid boardId,
            CancellationToken ct)
        {
            ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");

            await _boardReadAccessService.EnsureCanReadBoardAsync(
                boardId,
                _currentUser.UserId,
                "Board not found.",
                ct);

            var columns = await _columnRepository.GetColumnsForBoardForUserAsync(
                boardId,
                _currentUser.UserId,
                ct);

            if (columns is null)
                throw new NotFoundException("Board not found.");

            return columns
                .Select(column => new GetColumnListItemResponse(
                    column.Id,
                    column.BoardId,
                    column.Name,
                    column.Order,
                    column.Version,
                    column.IsActive))
                .ToList();
        }
    }
}
