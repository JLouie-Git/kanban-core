using KanbanCore.Application.Features.Columns.Update;
using KanbanCore.Application.Features.Columns.Delete;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Columns.GetList;
using KanbanCore.Application.Features.Columns.Reorder;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Services;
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

        public Task<ColumnDeletionContext?> GetColumnDeletionContextAsync(Guid columnId, string userId, CancellationToken ct)
        {
            return _kanbanDbContext.Columns
                .Include(column => column.Board).ThenInclude(board => board.Project)
                .Where(column => column.Id == columnId && column.Board.Project.OwnerUserId == userId)
                .Select(column => new ColumnDeletionContext(column,
                    _kanbanDbContext.TaskItems.Any(task => task.ColumnId == column.Id)))
                .SingleOrDefaultAsync(ct);
        }

        public Task<ColumnUpdateContext?> GetColumnUpdateContextAsync(Guid columnId, string userId, string name, CancellationToken ct)
        {
            var normalizedName = NameNormalizer.Normalize(name);
            return _kanbanDbContext.Columns
                .Include(column => column.Board).ThenInclude(board => board.Project)
                .Where(column => column.Id == columnId && column.Board.Project.OwnerUserId == userId)
                .Select(column => new ColumnUpdateContext(column,
                    _kanbanDbContext.Columns.Any(other => other.BoardId == column.BoardId && other.Id != column.Id &&
                        other.NormalizedName == normalizedName)))
                .SingleOrDefaultAsync(ct);
        }

        public Task AddAsync(Column column, CancellationToken ct)
            => _kanbanDbContext.Columns.AddAsync(column, ct).AsTask();

        public async Task<Column?> GetOwnedColumnWithBoardAsync(
            Guid columnId,
            string userId,
            CancellationToken ct)
        {
            return await _kanbanDbContext.Columns
                .Include(c => c.Board)
                    .ThenInclude(b => b.Project)
                .Where(c => c.Id == columnId && c.Board.Project.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }

        public Task<bool> ColumnHasTasksAsync(
            Guid boardId,
            Guid columnId,
            CancellationToken ct)
            => _kanbanDbContext.TaskItems
                .AsNoTracking()
                .AnyAsync(t => t.BoardId == boardId && t.ColumnId == columnId, ct);

        public Task<bool> ColumnExistsForBoardAsync(
            Guid boardId,
            Guid columnId,
            CancellationToken ct)
            => _kanbanDbContext.Columns
                .AsNoTracking()
                .AnyAsync(column => column.BoardId == boardId && column.Id == columnId, ct);

        public Task<bool> ColumnIsInactiveForBoardAsync(Guid boardId, Guid columnId, CancellationToken ct)
            => _kanbanDbContext.Columns.AsNoTracking()
                .AnyAsync(column => column.BoardId == boardId && column.Id == columnId && !column.IsActive, ct);

        public async Task DeleteAndCompactAsync(Column column, uint version, CancellationToken ct)
        {
            var strategy = _kanbanDbContext.Database.CreateExecutionStrategy();
            var attempt = 0;
            // Delete the column and close the order gap within each transaction attempt.
            async Task DeleteColumnAndCompactAsync(CancellationToken transactionCt)
            {
                var isRetry = attempt++ > 0;
                if (isRetry)
                    _kanbanDbContext.ChangeTracker.Clear();

                var columnForAttempt = isRetry
                    ? await LoadColumnForRetryAsync(column.Id, transactionCt)
                    : column;

                SetOriginalXmin(columnForAttempt, version);
                var deletedOrder = columnForAttempt.Order;
                var boardId = columnForAttempt.BoardId;

                _kanbanDbContext.Columns.Remove(columnForAttempt);
                await SaveChangesAsync(transactionCt);

                var columnsToCompact = await _kanbanDbContext.Columns
                    .Where(c => c.BoardId == boardId && c.Order > deletedOrder)
                    .OrderBy(c => c.Order)
                    .ThenBy(c => c.Id)
                    .ToListAsync(transactionCt);

                foreach (var remainingColumn in columnsToCompact)
                    remainingColumn.SetOrder(remainingColumn.Order - 1);

                await SaveChangesAsync(transactionCt);
            }

            // Confirm deletion using fresh state after an uncertain commit.
            async Task<bool> VerifyColumnDeletedAsync(CancellationToken verificationCt)
            {
                _kanbanDbContext.ChangeTracker.Clear();
                return !await _kanbanDbContext.Columns
                    .AsNoTracking()
                    .AnyAsync(existingColumn => existingColumn.Id == column.Id, verificationCt);
            }

            if (JoinUnitOfWorkTransaction()) {
                await DeleteColumnAndCompactAsync(ct);
                return;
            }

            await strategy.ExecuteInTransactionAsync(
                operation: DeleteColumnAndCompactAsync,
                verifySucceeded: VerifyColumnDeletedAsync,
                cancellationToken: ct);
        }

        public async Task<ColumnReorderResult?> ReorderAsync(Column column, int order, uint version, CancellationToken ct)
        {
            var strategy = _kanbanDbContext.Database.CreateExecutionStrategy();
            var attempt = 0;

            // Each attempt returns only the user move and immutable before/after ordering context.
            async Task<ColumnReorderResult?> ReorderColumnsAsync()
            {
                var isRetry = attempt++ > 0;
                if (isRetry)
                    _kanbanDbContext.ChangeTracker.Clear();

                var columnForAttempt = isRetry
                    ? await LoadColumnForRetryAsync(column.Id, ct)
                    : column;

                SetOriginalXmin(columnForAttempt, version);

                var columns = await _kanbanDbContext.Columns
                    .Where(c => c.BoardId == columnForAttempt.BoardId)
                    .OrderBy(c => c.Order)
                    .ThenBy(c => c.Id)
                    .ToListAsync(ct);

                var targetOrder = Math.Min(order, columns.Count);
                var originalOrder = columnForAttempt.Order;

                if (targetOrder == originalOrder)
                    return null;

                var previousColumns = columns.Select(c => new ColumnOrderSnapshot(c.Id, c.Name, c.Order)).ToArray();
                columnForAttempt.SetOrder(0);
                await SaveChangesAsync(ct);

                if (targetOrder < originalOrder)
                {
                    var columnsToShift = columns
                        .Where(c => c.Id != columnForAttempt.Id && c.Order >= targetOrder && c.Order < originalOrder)
                        .OrderByDescending(c => c.Order);

                    foreach (var shiftedColumn in columnsToShift)
                    {
                        shiftedColumn.SetOrder(shiftedColumn.Order + 1);
                        await SaveChangesAsync(ct);
                    }
                }
                else
                {
                    var columnsToShift = columns
                        .Where(c => c.Id != columnForAttempt.Id && c.Order > originalOrder && c.Order <= targetOrder)
                        .OrderBy(c => c.Order);

                    foreach (var shiftedColumn in columnsToShift)
                    {
                        shiftedColumn.SetOrder(shiftedColumn.Order - 1);
                        await SaveChangesAsync(ct);
                    }
                }

                columnForAttempt.SetOrder(targetOrder);
                await SaveChangesAsync(ct);
                var newColumns = columns.OrderBy(c => c.Order).ThenBy(c => c.Id)
                    .Select(c => new ColumnOrderSnapshot(c.Id, c.Name, c.Order)).ToArray();
                return new ColumnReorderResult(originalOrder, targetOrder, previousColumns, newColumns);
            }

            if (JoinUnitOfWorkTransaction())
                return await ReorderColumnsAsync();

            return await strategy.ExecuteAsync(async () => {
                await using var transaction = await _kanbanDbContext.Database.BeginTransactionAsync(ct);
                var result = await ReorderColumnsAsync();
                if (result is not null)
                    await transaction.CommitAsync(ct);
                return result;
            });
        }

        private async Task<Column> LoadColumnForRetryAsync(Guid columnId, CancellationToken ct)
        {
            return await _kanbanDbContext.Columns
                .SingleAsync(column => column.Id == columnId, ct);
        }

        public async Task<IReadOnlyList<ColumnListItemReadModel>?> GetColumnsForBoardForUserAsync(
            Guid boardId,
            string userId,
            CancellationToken ct)
        {
            return await _kanbanDbContext.Boards
                .AsNoTracking()
                .Where(b =>
                    b.Id == boardId &&
                    (b.Project.OwnerUserId == userId ||
                        b.Project.Members.Any(m => m.UserId == userId && m.IsActive)))
                .Select(b => b.Columns
                    .OrderBy(c => c.Order)
                    .ThenBy(c => c.Id)
                    .Select(c => new ColumnListItemReadModel(
                        c.Id,
                        c.BoardId,
                        c.Name,
                        c.Order,
                        c.Version,
                        c.IsActive))
                    .ToList())
                .FirstOrDefaultAsync(ct);
        }

        public Task<bool> ColumnNameExistsAsync(
            Guid boardId,
            string name,
            Guid excludedColumnId,
            CancellationToken ct)
        {
            var normalizedName = NameNormalizer.Normalize(name);

            return _kanbanDbContext.Columns
                .AsNoTracking()
                .AnyAsync(
                    c => c.BoardId == boardId &&
                        c.Id != excludedColumnId &&
                        c.NormalizedName == normalizedName,
                    ct);
        }

        public void SetOriginalXmin(Column column, uint version)
        {
            _kanbanDbContext.Entry(column)
                .Property(c => c.Version)
                .OriginalValue = version;
        }

        public async Task SaveChangesAsync(CancellationToken ct)
        {
            try
            {
                await _kanbanDbContext.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                DetachChangedColumns();
                throw new ConcurrencyException("Column was modified by another user.");
            }
            catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pgEx &&
                    pgEx.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation)
            {
                DetachChangedColumns();

                if (pgEx.SqlState == PostgresErrorCodes.ForeignKeyViolation)
                    throw new ConflictException("Column contains tasks.");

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

        private bool JoinUnitOfWorkTransaction()
        {
            var transaction = _kanbanDbContext.Database.CurrentTransaction;
            if (transaction is null)
                return false;

            if (!ReferenceEquals(transaction, _kanbanDbContext.UnitOfWorkTransaction))
                throw new InvalidOperationException("Column ordering can only join a transaction owned by the Kanban unit of work.");

            return true;
        }

        private void DetachChangedColumns()
        {
            var changedColumnEntries = _kanbanDbContext.ChangeTracker
                .Entries<Column>()
                .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                .ToList();

            foreach (var entry in changedColumnEntries)
                entry.State = EntityState.Detached;
        }
    }
}
