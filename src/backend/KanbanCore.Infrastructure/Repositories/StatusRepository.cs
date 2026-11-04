using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Application.Features.Statuses.Delete;
using KanbanCore.Application.Features.Statuses.Reorder;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Statuses.GetList;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Services;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KanbanCore.Infrastructure.Repositories
{
    public sealed class StatusRepository : IStatusRepository
    {
        private readonly KanbanDbContext _kanbanDbContext;

        public StatusRepository(KanbanDbContext kanbanDbContext)
        {
            _kanbanDbContext = kanbanDbContext;
        }

        public Task<StatusDeletionContext?> GetStatusDeletionContextAsync(Guid statusId, string userId, CancellationToken ct)
        {
            return _kanbanDbContext.Statuses
                .Include(status => status.Board).ThenInclude(board => board.Project)
                .Where(status => status.Id == statusId && status.Board.Project.OwnerUserId == userId)
                .Select(status => new StatusDeletionContext(status,
                    _kanbanDbContext.TaskItems.Any(task => task.StatusId == status.Id)))
                .SingleOrDefaultAsync(ct);
        }

        public Task<StatusUpdateContext?> GetStatusUpdateContextAsync(Guid statusId, string userId, string name, CancellationToken ct)
        {
            var normalizedName = NameNormalizer.Normalize(name);
            return _kanbanDbContext.Statuses
                .Include(status => status.Board).ThenInclude(board => board.Project)
                .Where(status => status.Id == statusId && status.Board.Project.OwnerUserId == userId)
                .Select(status => new StatusUpdateContext(status,
                    _kanbanDbContext.Statuses.Any(other => other.BoardId == status.BoardId && other.Id != status.Id &&
                        other.NormalizedName == normalizedName)))
                .SingleOrDefaultAsync(ct);
        }

        public Task AddAsync(Status status, CancellationToken ct)
            => _kanbanDbContext.Statuses.AddAsync(status, ct).AsTask();

        public Task<bool> StatusVersionMatchesAsync(Guid statusId, uint version, CancellationToken ct)
            => _kanbanDbContext.Statuses.AsNoTracking()
                .AnyAsync(status => status.Id == statusId && status.Version == version, ct);

        public async Task<Status?> GetOwnedStatusWithBoardAsync(
            Guid statusId,
            string userId,
            CancellationToken ct)
        {
            return await _kanbanDbContext.Statuses
                .Include(s => s.Board)
                    .ThenInclude(b => b.Project)
                .Where(s => s.Id == statusId && s.Board.Project.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }

        public async Task<IReadOnlyList<StatusListItemReadModel>?> GetStatusesForBoardForUserAsync(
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
                .Select(b => b.Statuses
                    .OrderBy(s => s.Order)
                    .ThenBy(s => s.Name)
                    .ThenBy(s => s.Id)
                    .Select(s => new StatusListItemReadModel(
                        s.Id,
                        s.BoardId,
                        s.Name,
                        s.Version,
                        s.IsActive,
                        s.Outcome,
                        s.Order))
                    .ToList())
                .FirstOrDefaultAsync(ct);
        }

        public Task<bool> StatusNameExistsAsync(
            Guid boardId,
            string name,
            Guid excludedStatusId,
            CancellationToken ct)
        {
            var normalizedName = NameNormalizer.Normalize(name);

            return _kanbanDbContext.Statuses
                .AsNoTracking()
                .AnyAsync(
                    s => s.BoardId == boardId &&
                        s.Id != excludedStatusId &&
                        s.NormalizedName == normalizedName,
                    ct);
        }

        public Task<bool> StatusHasTasksAsync(
            Guid boardId,
            Guid statusId,
            CancellationToken ct)
            => _kanbanDbContext.TaskItems
                .AsNoTracking()
                .AnyAsync(t => t.BoardId == boardId && t.StatusId == statusId, ct);

        public Task<bool> StatusIsInactiveForBoardAsync(Guid boardId, Guid statusId, CancellationToken ct)
            => _kanbanDbContext.Statuses
                .AsNoTracking()
                .AnyAsync(status => status.BoardId == boardId && status.Id == statusId && !status.IsActive, ct);

        public void Remove(Status status)
        {
            _kanbanDbContext.Statuses.Remove(status);
        }

        public void SetOriginalXmin(Status status, uint version)
        {
            _kanbanDbContext.Entry(status)
                .Property(s => s.Version)
                .OriginalValue = version;
        }

        public async Task<StatusReorderResult?> ReorderAsync(Status status, int order, uint version, CancellationToken ct)
        {
            var strategy = _kanbanDbContext.Database.CreateExecutionStrategy();
            var attempt = 0;
            List<Status> statuses = [];
            var committed = false;
            StatusReorderResult? result = null;
            (uint Version, int Order)? writtenOrder = null;

            // Match task and outcome writes: lock statuses before the board, retaining locks through commit.
            async Task ReorderStatusesAsync(CancellationToken transactionCt)
            {
                writtenOrder = null;
                result = null;
                if (attempt++ > 0)
                    _kanbanDbContext.ChangeTracker.Clear();

                var statusQuery = _kanbanDbContext.Database.IsRelational()
                    ? _kanbanDbContext.Statuses.FromSqlInterpolated(
                        $"SELECT *, xmin FROM \"Statuses\" WHERE \"BoardId\" = {status.BoardId} ORDER BY \"Id\" FOR UPDATE")
                    : _kanbanDbContext.Statuses.Where(candidate => candidate.BoardId == status.BoardId);
                statuses = await statusQuery.ToListAsync(transactionCt);

                await LockBoardOrderAsync(status.BoardId, transactionCt);
                // Creation can finish while we wait for the board. Never update a row we did not lock first.
                var currentStatusCount = await _kanbanDbContext.Statuses
                    .CountAsync(candidate => candidate.BoardId == status.BoardId, transactionCt);
                if (currentStatusCount != statuses.Count)
                    throw new ConcurrencyException("Status order was modified by another user.");

                statuses = statuses.OrderBy(candidate => candidate.Order)
                    .ThenBy(candidate => candidate.Name)
                    .ThenBy(candidate => candidate.Id)
                    .ToList();
                var moving = statuses.SingleOrDefault(candidate => candidate.Id == status.Id);
                if (moving is null)
                    throw new ConcurrencyException("Status was modified by another user.");

                // The handler may have loaded this entity before waiting for the board lock.
                var movingEntry = _kanbanDbContext.Entry(moving);
                await movingEntry.ReloadAsync(transactionCt);
                if (movingEntry.State == EntityState.Detached || moving.Version != version)
                    throw new ConcurrencyException("Status was modified by another user.");

                var previousStatuses = statuses.Select(candidate =>
                    new StatusOrderSnapshot(candidate.Id, candidate.Name, candidate.Outcome, candidate.Order)).ToArray();
                var previousIndex = statuses.IndexOf(moving);
                var previousOrder = moving.Order;
                statuses.Remove(moving);
                var targetIndex = Math.Min(order - 1, statuses.Count);
                statuses.Insert(targetIndex, moving);
                if (previousIndex == targetIndex && statuses.Select(candidate => candidate.Order)
                    .SequenceEqual(Enumerable.Range(1, statuses.Count)))
                    return;

                // Free the moving status's position, as in task reordering. Zero is transaction-local.
                movingEntry.Property(candidate => candidate.Order).CurrentValue = 0;
                await _kanbanDbContext.SaveChangesAsync(transactionCt);

                // Shift toward larger positions from the bottom to avoid unique-index collisions.
                for (var index = statuses.Count - 1; index >= 0; index--) {
                    var candidate = statuses[index];
                    if (candidate.Id == moving.Id || candidate.Order >= index + 1) continue;
                    candidate.SetOrder(index + 1);
                    await _kanbanDbContext.SaveChangesAsync(transactionCt);
                }

                // Shift toward smaller positions from the top, also closing gaps left by deletion.
                for (var index = 0; index < statuses.Count; index++) {
                    var candidate = statuses[index];
                    if (candidate.Id == moving.Id || candidate.Order <= index + 1) continue;
                    candidate.SetOrder(index + 1);
                    await _kanbanDbContext.SaveChangesAsync(transactionCt);
                }

                moving.SetOrder(targetIndex + 1);
                await _kanbanDbContext.SaveChangesAsync(transactionCt);
                writtenOrder = (moving.Version, moving.Order);
                if (previousIndex != targetIndex) {
                    var newStatuses = statuses.Select(candidate =>
                        new StatusOrderSnapshot(candidate.Id, candidate.Name, candidate.Outcome, candidate.Order)).ToArray();
                    result = new StatusReorderResult(previousOrder, moving.Order, previousStatuses, newStatuses);
                }
            }

            // Confirm this transaction's moving-row version, not merely another writer's matching order.
            async Task<bool> VerifyReorderCommittedAsync(CancellationToken verificationCt)
            {
                if (writtenOrder is null)
                    return false;

                var savedOrder = writtenOrder.Value;
                return await _kanbanDbContext.Statuses
                    .AsNoTracking()
                    .AnyAsync(candidate =>
                        candidate.Id == status.Id &&
                        candidate.Version == savedOrder.Version &&
                        candidate.Order == savedOrder.Order,
                        verificationCt);
            }

            try {
                if (_kanbanDbContext.Database.CurrentTransaction is not null) {
                    if (!ReferenceEquals(_kanbanDbContext.Database.CurrentTransaction, _kanbanDbContext.UnitOfWorkTransaction))
                        throw new InvalidOperationException("Status reordering requires the Kanban unit-of-work transaction.");
                    await ReorderStatusesAsync(ct);
                } else {
                    await strategy.ExecuteInTransactionAsync(
                        operation: ReorderStatusesAsync,
                        verifySucceeded: VerifyReorderCommittedAsync,
                        cancellationToken: ct);
                }
                committed = true;
            } catch (DbUpdateConcurrencyException) {
                throw new ConcurrencyException("Status was modified by another user.");
            } catch (PostgresException exception)
                when (exception.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
            {
                throw new ConcurrencyException("Status was modified by another user.");
            } catch (DbUpdateException exception)
                when (exception.InnerException is PostgresException postgres &&
                    postgres.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
            {
                throw new ConcurrencyException("Status was modified by another user.");
            } catch (DbUpdateException exception)
                when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_Statuses_BoardId_Order" })
            {
                throw new ConcurrencyException("Status order was modified by another user.");
            } finally {
                if (!committed) {
                    // Intermediate saves accept versions that a rolled-back transaction never committed.
                    foreach (var candidate in statuses)
                        _kanbanDbContext.Entry(candidate).State = EntityState.Detached;
                    _kanbanDbContext.Entry(status).State = EntityState.Detached;
                }
            }
            return result;
        }

        public async Task SaveChangesAsync(CancellationToken ct)
        {
            var isStatusCreation = _kanbanDbContext.UnitOfWorkTransaction is not null &&
                ReferenceEquals(_kanbanDbContext.Database.CurrentTransaction, _kanbanDbContext.UnitOfWorkTransaction) &&
                _kanbanDbContext.ChangeTracker.Entries<Status>().Any(entry => entry.State == EntityState.Added);

            try {
                if (!_kanbanDbContext.Database.IsRelational() ||
                    _kanbanDbContext.Database.CurrentTransaction is not null)
                {
                    await AllocateNewStatusOrderAsync(ct);
                    await ApplyOutcomeChangesAsync(ct);
                    await _kanbanDbContext.SaveChangesAsync(ct);
                } else {
                    await SaveChangesInTransactionAsync(ct);
                }
            } catch (DbUpdateConcurrencyException) {
                DetachChangedStatuses();
                throw new ConcurrencyException("Status was modified by another user.");
            } catch (PostgresException ex)
                when (ex.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
            {
                DetachChangedStatuses();
                if (isStatusCreation)
                    throw new StatusOrderAllocationException();
                throw new ConcurrencyException("Status was modified by another user.");
            } catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pgException &&
                    pgException.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
            {
                DetachChangedStatuses();
                if (isStatusCreation)
                    throw new StatusOrderAllocationException();
                throw new ConcurrencyException("Status was modified by another user.");
            } catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pgEx &&
                    pgEx.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation)
            {
                DetachChangedStatuses();

                if (isStatusCreation && pgEx.ConstraintName == "IX_Statuses_BoardId_Order")
                    throw new StatusOrderAllocationException();

                if (pgEx.SqlState == PostgresErrorCodes.ForeignKeyViolation) {
                    var foreignKeyMessage = pgEx.ConstraintName switch {
                        "FK_Tasks_Statuses_BoardId_StatusId" => "Status is used by tasks.",
                        _ => "Board no longer exists."
                    };

                    throw new ConflictException(foreignKeyMessage);
                }

                var message = pgEx.ConstraintName switch {
                    "IX_Statuses_BoardId_NormalizedName" => "Status name already exists.",
                    _ => "A duplicate record already exists."
                };

                throw new ConflictException(message);
            }
        }

        private async Task SaveChangesInTransactionAsync(CancellationToken ct)
        {
            var strategy = _kanbanDbContext.Database.CreateExecutionStrategy();
            (Guid Id, uint Version, bool IsDeleted)? writtenStatus = null;

            // Save status and task outcome changes together, retaining state until commit is confirmed.
            async Task<int> SaveStatusChangesAsync(CancellationToken transactionCt)
            {
                writtenStatus = null;
                await AllocateNewStatusOrderAsync(transactionCt);
                await ApplyOutcomeChangesAsync(transactionCt);
                var changes = await _kanbanDbContext.SaveChangesAsync(acceptAllChangesOnSuccess: false, transactionCt);

                var changedStatusEntry = _kanbanDbContext.ChangeTracker
                    .Entries<Status>()
                    .FirstOrDefault(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
                if (changedStatusEntry is not null)
                    writtenStatus = (
                        changedStatusEntry.Entity.Id,
                        changedStatusEntry.Property(status => status.Version).CurrentValue,
                        changedStatusEntry.State == EntityState.Deleted);

                return changes;
            }

            // Recover an uncertain commit using the saved version, or row absence for a deletion.
            async Task<bool> VerifyStatusCommitAsync(CancellationToken verificationCt)
            {
                if (writtenStatus is null)
                    return false;

                var savedStatus = writtenStatus.Value;
                if (savedStatus.IsDeleted) {
                    return !await _kanbanDbContext.Statuses
                        .AsNoTracking()
                        .AnyAsync(status => status.Id == savedStatus.Id, verificationCt);
                }

                return await _kanbanDbContext.Statuses
                    .AsNoTracking()
                    .AnyAsync(status => status.Id == savedStatus.Id && status.Version == savedStatus.Version, verificationCt);
            }

            await strategy.ExecuteInTransactionAsync(
                operation: SaveStatusChangesAsync,
                verifySucceeded: VerifyStatusCommitAsync,
                cancellationToken: ct);
            _kanbanDbContext.ChangeTracker.AcceptAllChanges();
        }

        private async Task LockBoardOrderAsync(Guid boardId, CancellationToken ct)
        {
            if (_kanbanDbContext.Database.IsRelational())
                await _kanbanDbContext.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"Boards\" WHERE \"Id\" = {boardId} FOR UPDATE", ct);
        }

        private async Task AllocateNewStatusOrderAsync(CancellationToken ct)
        {
            var added = _kanbanDbContext.ChangeTracker.Entries<Status>()
                .SingleOrDefault(entry => entry.State == EntityState.Added);
            if (added is null) return;

            await LockBoardOrderAsync(added.Entity.BoardId, ct);
            var lastOrder = await _kanbanDbContext.Statuses
                .Where(status => status.BoardId == added.Entity.BoardId)
                .MaxAsync(status => (int?)status.Order, ct) ?? 0;
            added.Entity.SetOrder(lastOrder + 1);
        }

        private void DetachChangedStatuses()
        {
            BoardFinishedStateUpdater.DetachChanges(_kanbanDbContext);
            var changedStatusEntries = _kanbanDbContext.ChangeTracker
                .Entries<Status>()
                .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                .ToList();

            foreach (var entry in changedStatusEntries)
                entry.State = EntityState.Detached;

            var modifiedTaskEntries = _kanbanDbContext.ChangeTracker
                .Entries<TaskItem>()
                .Where(entry => entry.State == EntityState.Modified)
                .ToList();

            foreach (var entry in modifiedTaskEntries)
                entry.State = EntityState.Detached;
        }

        private async Task ApplyOutcomeChangesAsync(CancellationToken ct)
        {
            var statusEntry = _kanbanDbContext.ChangeTracker
                .Entries<Status>()
                .SingleOrDefault(entry =>
                    entry.State == EntityState.Modified &&
                    entry.Property(status => status.Outcome).IsModified);

            if (statusEntry is null)
                return;

            var status = statusEntry.Entity;
            var previousOutcome = statusEntry.Property(status => status.Outcome).OriginalValue;

            if (_kanbanDbContext.Database.IsRelational()) {
                await _kanbanDbContext.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"Statuses\" WHERE \"Id\" = {status.Id} FOR UPDATE",
                    ct);
            }

            var tasks = await _kanbanDbContext.TaskItems
                .Where(task => task.BoardId == status.BoardId && task.StatusId == status.Id)
                .ToListAsync(ct);
            foreach (var task in tasks)
                task.ApplyStatusOutcome(status, previousOutcome);

            await BoardFinishedStateUpdater.ApplyAsync(_kanbanDbContext, status.BoardId, ct);
        }
    }
}
