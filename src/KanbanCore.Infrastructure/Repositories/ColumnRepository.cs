using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Columns.GetList;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KanbanCore.Infrastructure.Repositories
{
    public sealed class ColumnRepository : IColumnRepository
    {
        private readonly KanbanDbContext _kanbanDbContext;

        public ColumnRepository(KanbanDbContext kanbanDbContext)
        {
            _kanbanDbContext = kanbanDbContext;
        }

        public Task AddAsync(Column column, CancellationToken ct)
            => _kanbanDbContext.Columns.AddAsync(column, ct).AsTask();

        public async Task<IReadOnlyList<ColumnListItemReadModel>?> GetColumnsForBoardForUserAsync(
            Guid boardId,
            string userId,
            CancellationToken ct)
        {
            var canAccessBoard = await _kanbanDbContext.Boards
                .AsNoTracking()
                .AnyAsync(b =>
                    b.Id == boardId &&
                    (b.Project.OwnerUserId == userId ||
                        b.Project.Members.Any(m => m.UserId == userId && m.IsActive)),
                    ct);

            if (!canAccessBoard)
                return null;

            return await _kanbanDbContext.Columns
                .AsNoTracking()
                .Where(c => c.BoardId == boardId)
                .OrderBy(c => c.Order)
                .ThenBy(c => c.Id)
                .Select(c => new ColumnListItemReadModel(
                    c.Id,
                    c.BoardId,
                    c.Name,
                    c.Order))
                .ToListAsync(ct);
        }

        public async Task SaveChangesAsync(CancellationToken ct)
        {
            try
            {
                await _kanbanDbContext.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                DetachPendingAddedColumns();
                throw new ConcurrencyException("Column was modified by another user.");
            }
            catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pgEx &&
                    pgEx.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                DetachPendingAddedColumns();

                var message = pgEx.ConstraintName switch
                {
                    "IX_Columns_BoardId_NormalizedName" => "Column name already exists.",
                    "IX_Columns_BoardId_Order" => null,
                    _ => "A duplicate record already exists."
                };

                if (message is null)
                    throw new ColumnOrderAllocationException();

                throw new ConflictException(message);
            }
        }

        private void DetachPendingAddedColumns()
        {
            var pendingColumnEntries = _kanbanDbContext.ChangeTracker
                .Entries<Column>()
                .Where(entry => entry.State == EntityState.Added)
                .ToList();

            foreach (var entry in pendingColumnEntries)
                entry.State = EntityState.Detached;
        }
    }
}
