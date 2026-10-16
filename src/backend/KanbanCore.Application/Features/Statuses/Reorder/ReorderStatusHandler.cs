using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Statuses.Reorder;

public sealed class ReorderStatusHandler(IStatusRepository repository, ICurrentUser currentUser, IBoardChangeNotifier notifier)
{
    public async Task HandleAsync(Guid boardId, Guid statusId, ReorderStatusRequest request, CancellationToken ct)
    {
        if (boardId == Guid.Empty)
            throw new ArgumentException("Board ID is required.", nameof(boardId));
        if (statusId == Guid.Empty)
            throw new ArgumentException("Status ID is required.", nameof(statusId));
        if (request.Order < 1)
            throw new ArgumentException("Order must be greater than or equal to 1.", nameof(request.Order));

        var status = await repository.GetOwnedStatusWithBoardAsync(statusId, currentUser.UserId, ct);
        if (status is null || status.BoardId != boardId)
            throw new NotFoundException("Status not found.");
        if (!status.Board.Project.IsActive)
            throw new ConflictException("Project is inactive.");
        if (!status.Board.IsActive)
            throw new ConflictException("Board is inactive.");

        await repository.ReorderAsync(status, request.Order, request.Version, ct);
        await notifier.NotifyAsync(new BoardStatusesChanged(
            status.Board.ProjectId, boardId, BoardStatusChangeReasons.Reordered), CancellationToken.None);
    }
}
