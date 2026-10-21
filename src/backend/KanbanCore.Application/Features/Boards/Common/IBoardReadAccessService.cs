namespace KanbanCore.Application.Features.Boards.Common
{
    public interface IBoardReadAccessService
    {
        Task EnsureCanReadBoardAsync(
            Guid boardId,
            string requestorUserId,
            string notFoundMessage,
            CancellationToken ct);
    }
}
