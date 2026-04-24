using KanbanCore.Application.Common.Exceptions;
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
