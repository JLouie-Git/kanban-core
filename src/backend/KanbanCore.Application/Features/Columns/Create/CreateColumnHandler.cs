using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Services;

namespace KanbanCore.Application.Features.Columns.Create
{
    public sealed class CreateColumnHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IColumnRepository _columnRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;

        public CreateColumnHandler(
            IBoardRepository boardRepository,
            IColumnRepository columnRepository,
            ICurrentUser currentUser,
            IBoardChangeNotifier notifier)
        {
            _boardRepository = boardRepository;
            _columnRepository = columnRepository;
            _currentUser = currentUser;
            _notifier = notifier;
        }

        public async Task<CreateColumnResponse> HandleAsync(
            Guid boardId,
            CreateColumnRequest request,
            CancellationToken ct)
        {
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            var name = request.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Column name is required.", nameof(request.Name));

            try {
                for (var attempt = 0; attempt < Constants.MaxColumnCreateAttempts; attempt++) {
                    try {
                        return await TryCreateAsync(boardId, name, ct);
                    } catch (ColumnOrderAllocationException) when (attempt < Constants.MaxColumnCreateAttempts - 1) {
                        // Retry with a fresh board snapshot so order can be recalculated.
                    }
                }
            } catch (ColumnOrderAllocationException) {
                throw new ConcurrencyException("Column order was modified by another user.");
            }

            throw new InvalidOperationException("Column creation retry loop exited unexpectedly.");
        }

        private async Task<CreateColumnResponse> TryCreateAsync(
            Guid boardId,
            string name,
            CancellationToken ct)
        {
            var ownerId = _currentUser.UserId;
            var board = await _boardRepository.GetOwnedBoardWithColumnsAsync(boardId, ownerId, ct);
            if (board is null)
                throw new NotFoundException("Board not found.");

            if (!board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!board.IsActive)
                throw new ConflictException("Board is inactive.");

            var normalizedName = NameNormalizer.Normalize(name);
            if (board.Columns.Any(c => c.NormalizedName == normalizedName))
                throw new ConflictException("Column name already exists.");

            var column = board.AddColumn(name);

            await _columnRepository.AddAsync(column, ct);
            await _columnRepository.SaveChangesAsync(ct);

            var notification = new BoardColumnsChanged(
                ProjectId: board.ProjectId,
                BoardId: boardId,
                Reason: BoardColumnChangeReasons.Created);

            await _notifier.NotifyAsync(notification, CancellationToken.None);

            return new CreateColumnResponse(
                column.Id,
                column.BoardId,
                column.Name,
                column.Order,
                column.Version);
        }
    }
}
