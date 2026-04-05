using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KanbanCore.Infrastructure.Repositories
{
    public sealed class ProjectRepository : IProjectRepository
    {
        private readonly KanbanDbContext _dbContext;

        public ProjectRepository(KanbanDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public Task AddAsync(Project project, CancellationToken ct)
            => _dbContext.AddAsync(project, ct).AsTask();

        public Task<bool> ProjectNameExistsForOwnerAsync(string ownerUserId, string name, CancellationToken ct)
            => _dbContext.Projects.AnyAsync(p => p.OwnerUserId == ownerUserId && p.Name == name, ct);

        public async Task SaveChangesAsync(CancellationToken ct)
        {
            try {
                await _dbContext.SaveChangesAsync(ct);
            } catch (DbUpdateConcurrencyException) {
                throw new ConcurrencyException("Project was modified by another user.");
            } catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pgEx &&
                    pgEx.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                var message = pgEx.ConstraintName switch {
                    "IX_Projects_OwnerUserId_Name" => "Project name already exists.",
                    "PK_ProjectMembers" => "User is already a member of this project.",
                    _ => "A duplicate record already exists."
                };

                throw new ConflictException(message);
            }
        }

        public async Task<List<Project>> GetMyProjectOverviewsAsync(string userId, CancellationToken ct)
        {
            // Owned OR a member
            return await _dbContext.Projects
                .AsNoTracking()
                .Where(p => p.OwnerUserId == userId || p.Members.Any(m => m.UserId == userId))
                .OrderByDescending(p => p.UpdatedAt)
                .ToListAsync(ct);
        }

        public async Task<Project?> GetProjectOverviewForUserAsync(Guid projectId, string userId, CancellationToken ct)
        {
            return await _dbContext.Projects
                .AsNoTracking()
                .Where(p => p.Id == projectId &&
                    (p.OwnerUserId == userId || p.Members.Any(m => m.UserId == userId)))
                .FirstOrDefaultAsync(ct);
        }

        public async Task<Project?> GetByIdForOwnedProjectAsync(Guid projectId, string userId, CancellationToken ct)
        {
            return await _dbContext.Projects
                .Where(p => p.Id == projectId && p.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }

        public void SetOriginalXmin(Project project, uint version)
        {
            _dbContext.Entry(project)
                .Property(p => p.Version)
                .OriginalValue = version;
        }

        public async Task<bool> IsProjectOwnerAsync(Guid projectId, string userId, CancellationToken ct) 
            => await _dbContext.Projects.AsNoTracking().AnyAsync(p => p.Id == projectId && p.OwnerUserId == userId, ct);
    
        public async Task<(bool Exists, bool IsActive)> GetProjectStatusAsync(Guid projectId, CancellationToken ct)
        {
            var result = await _dbContext.Projects
                .AsNoTracking()
                .Where(p => p.Id == projectId)
                .Select(p => (bool?)p.IsActive)
                .FirstOrDefaultAsync(ct);

            return result is null
                ? (false, false)
                : (true, result.Value);
        }

        public async Task<Project?> GetByIdForOwnedProjectWithMembersAsync(
            Guid projectId,
            string userId,
            CancellationToken ct)
        {
            return await _dbContext.Projects
                .Include(p => p.Members)
                .Where(p => p.Id == projectId && p.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }

        public async Task<Project?> GetByIdForOwnedProjectWithMembersNoTrackingAsync(
            Guid projectId,
            string userId,
            CancellationToken ct)
        {
            return await _dbContext.Projects
                .AsNoTracking()
                .Include(p => p.Members)
                .Where(p => p.Id == projectId && p.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }
    }
}
