using KanbanCore.Domain.Entities;
using KanbanCore.Application.Features.Columns.Reorder;
using KanbanCore.Application.Features.Columns.GetList;

namespace KanbanCore.Application.Persistence
{
    public interface IColumnRepository
    {
        Task AddAsync(Column column, CancellationToken ct);
        Task<Column?> GetOwnedColumnWithBoardAsync(Guid columnId, string userId, CancellationToken ct);
        Task<bool> ColumnHasTasksAsync(Guid boardId, Guid columnId, CancellationToken ct);
        Task<bool> ColumnExistsForBoardAsync(Guid boardId, Guid columnId, CancellationToken ct);
        Task<bool> ColumnIsInactiveForBoardAsync(Guid boardId, Guid columnId, CancellationToken ct);
        Task DeleteAndCompactAsync(Column column, uint version, CancellationToken ct);
        Task<ColumnReorderResult?> ReorderAsync(Column column, int order, uint version, CancellationToken ct);
        Task<IReadOnlyList<ColumnListItemReadModel>?> GetColumnsForBoardForUserAsync(Guid boardId, string userId, CancellationToken ct);
        Task<bool> ColumnNameExistsAsync(Guid boardId, string name, Guid excludedColumnId, CancellationToken ct);
        void SetOriginalXmin(Column column, uint version);
        Task SaveChangesAsync(CancellationToken ct);
    }
}
