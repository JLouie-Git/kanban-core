using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Columns.GetList
{
    public sealed class GetColumnsHandler
    {
        private readonly IColumnRepository _columnRepository;
        private readonly ICurrentUser _currentUser;

        public GetColumnsHandler(
            IColumnRepository columnRepository,
            ICurrentUser currentUser)
        {
            _columnRepository = columnRepository;
            _currentUser = currentUser;
        }

        public async Task<IReadOnlyList<GetColumnListItemResponse>> HandleAsync(
            Guid boardId,
            CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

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
                    column.Version))
                .ToList();
        }
    }
}
