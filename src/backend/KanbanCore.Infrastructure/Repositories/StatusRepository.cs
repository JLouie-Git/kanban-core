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

        public Task AddAsync(Status status, CancellationToken ct)
            => _kanbanDbContext.Statuses.AddAsync(status, ct).AsTask();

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
                    .OrderBy(s => s.Name)
                    .ThenBy(s => s.Id)
                    .Select(s => new StatusListItemReadModel(
                        s.Id,
                        s.BoardId,
                        s.Name,
                        s.Version,
                        s.IsActive))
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

        public async Task DeleteAsync(Status status, uint version, CancellationToken ct)
        {
            SetOriginalXmin(status, version);
            _kanbanDbContext.Statuses.Remove(status);
            await SaveChangesAsync(ct);
        }

        public void SetOriginalXmin(Status status, uint version)
        {
            _kanbanDbContext.Entry(status)
                .Property(s => s.Version)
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
                DetachChangedStatuses();
                throw new ConcurrencyException("Status was modified by another user.");
            }
            catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pgEx &&
                    pgEx.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation)
            {
                DetachChangedStatuses();

                if (pgEx.SqlState == PostgresErrorCodes.ForeignKeyViolation)
                {
                    var foreignKeyMessage = pgEx.ConstraintName switch
                    {
                        "FK_Tasks_Statuses_BoardId_StatusId" => "Status is used by tasks.",
                        _ => "Board no longer exists."
                    };

                    throw new ConflictException(foreignKeyMessage);
                }

                var message = pgEx.ConstraintName switch
                {
                    "IX_Statuses_BoardId_NormalizedName" => "Status name already exists.",
                    _ => "A duplicate record already exists."
                };

                throw new ConflictException(message);
            }
        }

        private void DetachChangedStatuses()
        {
            var changedStatusEntries = _kanbanDbContext.ChangeTracker
                .Entries<Status>()
                .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                .ToList();

            foreach (var entry in changedStatusEntries)
                entry.State = EntityState.Detached;
        }
    }
}
