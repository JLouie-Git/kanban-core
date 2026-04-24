using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Persistence
{
    public interface IColumnRepository
    {
        Task AddAsync(Column column, CancellationToken ct);
        Task SaveChangesAsync(CancellationToken ct);
    }
}
