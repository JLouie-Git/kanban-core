using KanbanCore.Domain.Entities;
using KanbanCore.Application.Features.Columns.GetList;

namespace KanbanCore.Application.Persistence
{
    public interface IColumnRepository
    {
        Task AddAsync(Column column, CancellationToken ct);
        Task<IReadOnlyList<ColumnListItemReadModel>?> GetColumnsForBoardForUserAsync(Guid boardId, string userId, CancellationToken ct);
        Task SaveChangesAsync(CancellationToken ct);
    }
}
