using KanbanCore.Domain.Entities;
using KanbanCore.Application.Features.Statuses.GetList;

namespace KanbanCore.Application.Persistence
{
    public interface IStatusRepository
    {
        Task AddAsync(Status status, CancellationToken ct);
        Task<IReadOnlyList<StatusListItemReadModel>?> GetStatusesForBoardForUserAsync(Guid boardId, string userId, CancellationToken ct);
        Task SaveChangesAsync(CancellationToken ct);
    }
}
