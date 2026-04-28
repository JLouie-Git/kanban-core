using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Statuses.GetList;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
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
                        s.Version))
                    .ToList())
                .FirstOrDefaultAsync(ct);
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
                    throw new ConflictException("Board no longer exists.");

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
