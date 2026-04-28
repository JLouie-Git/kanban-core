using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Persistence
{
    public interface IStatusRepository
    {
        Task AddAsync(Status status, CancellationToken ct);
        Task SaveChangesAsync(CancellationToken ct);
    }
}
