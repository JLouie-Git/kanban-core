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
                throw new ConcurrencyException("Column was modified by another user.");
            }
            catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pgEx &&
                    pgEx.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                var message = pgEx.ConstraintName switch
                {
                    "IX_Columns_BoardId_NormalizedName" => "Column name already exists.",
                    _ => "A duplicate record already exists."
                };

                throw new ConflictException(message);
            }
        }
    }
}
