namespace KanbanCore.Application.Common.Abstractions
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
