using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Columns.ActiveState
{
    public sealed class UpdateColumnActiveStateHandler
    {
        private readonly IColumnRepository _repository;
        private readonly ICurrentUser _currentUser;

        public UpdateColumnActiveStateHandler(IColumnRepository repository, ICurrentUser currentUser)
        {
            _repository = repository;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid boardId, Guid columnId, UpdateColumnActiveStateRequest request, CancellationToken ct)
        {
            var column = await _repository.GetOwnedColumnWithBoardAsync(columnId, _currentUser.UserId, ct);
            if (column is null || column.BoardId != boardId)
                throw new NotFoundException("Column not found.");
            if (!column.Board.Project.IsActive)
                throw new ConflictException("Project is inactive.");
            if (!column.Board.IsActive)
                throw new ConflictException("Board is inactive.");
            if (column.IsActive == request.IsActive)
                throw new ConflictException($"Column is already {(request.IsActive ? "active" : "inactive")}.");

            _repository.SetOriginalXmin(column, request.Version);
            column.SetActiveState(request.IsActive);
            await _repository.SaveChangesAsync(ct);
        }
    }
}
