using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Application.Features.Statuses.Delete;
using KanbanCore.Domain.Entities;
using KanbanCore.Application.Features.Statuses.GetList;
using KanbanCore.Application.Features.Statuses.Reorder;

namespace KanbanCore.Application.Persistence
{
    public interface IStatusRepository
    {
        Task AddAsync(Status status, CancellationToken ct);
        Task<StatusUpdateContext?> GetStatusUpdateContextAsync(Guid statusId, string userId, string name, CancellationToken ct);
        Task<StatusDeletionContext?> GetStatusDeletionContextAsync(Guid statusId, string userId, CancellationToken ct);
        Task<Status?> GetOwnedStatusWithBoardAsync(Guid statusId, string userId, CancellationToken ct);
        Task<IReadOnlyList<StatusListItemReadModel>?> GetStatusesForBoardForUserAsync(
            Guid boardId,
            string userId,
            CancellationToken ct);

        Task<bool> StatusNameExistsAsync(
            Guid boardId,
            string name,
            Guid excludedStatusId,
            CancellationToken ct);

        Task<bool> StatusHasTasksAsync(Guid boardId, Guid statusId, CancellationToken ct);
        Task<bool> StatusIsInactiveForBoardAsync(Guid boardId, Guid statusId, CancellationToken ct);
        void Remove(Status status);
        Task<StatusReorderResult?> ReorderAsync(Status status, int order, uint version, CancellationToken ct);
        void SetOriginalXmin(Status status, uint version);
        Task SaveChangesAsync(CancellationToken ct);
        Task<bool> StatusVersionMatchesAsync(Guid statusId, uint version, CancellationToken ct);
    }
}
