using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Features.Admin.Users.Deactivate;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Services;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KanbanCore.Infrastructure.Repositories
{
    public sealed class ProjectRepository : IProjectRepository
    {
        private readonly KanbanDbContext _kanbanDbContext;
        private readonly AppDbContext _appDbContext;

        public ProjectRepository(KanbanDbContext kanbanDbContext, AppDbContext appDbContext)
        {
            _kanbanDbContext = kanbanDbContext;
            _appDbContext = appDbContext;
        }

        public Task AddAsync(Project project, CancellationToken ct)
            => _kanbanDbContext.AddAsync(project, ct).AsTask();

        public Task<bool> ProjectNameExistsForOwnerAsync(string ownerUserId, string name, CancellationToken ct)
        {
            var normalizedName = NameNormalizer.Normalize(name);

            return _kanbanDbContext.Projects
                .AsNoTracking()
                .AnyAsync(p => p.OwnerUserId == ownerUserId && p.NormalizedName == normalizedName, ct);
        } 

        public async Task SaveChangesAsync(CancellationToken ct)
        {
            try {
                await _kanbanDbContext.SaveChangesAsync(ct);
            } catch (DbUpdateConcurrencyException) {
                throw new ConcurrencyException("Project was modified by another user.");
            } catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pgEx &&
                    pgEx.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                var message = pgEx.ConstraintName switch {
                    "IX_Projects_OwnerUserId_NormalizedName" => "Project name already exists.",
                    "IX_Projects_OwnerUserId_Name_CI" => "Project name already exists.",
                    "PK_ProjectMembers" => "User is already a member of this project.",
                    _ => "A duplicate record already exists."
                };

                throw new ConflictException(message);
            }
        }

        public async Task<PagedResponse<ProjectListItemReadModel>> GetMyProjectOverviewsAsync(
            string userId,
            int page,
            int pageSize,
            CancellationToken ct)
        {
            var baseQuery = _kanbanDbContext.Projects
                .AsNoTracking()
                .Where(p => p.OwnerUserId == userId || p.Members.Any(m => m.UserId == userId));

            var totalCount = await baseQuery.CountAsync(ct);
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

            var items = await baseQuery
                .OrderByDescending(p => p.IsActive)
                .ThenByDescending(p => p.UpdatedAt)
                .ThenBy(p => p.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(p => new ProjectListItemReadModel(
                    p.Id,
                    p.Name,
                    p.Description,
                    p.IsActive,
                    p.UpdatedAt,
                    p.Boards.Count,
                    p.Members.Count(m => m.IsActive)))
                .ToListAsync(ct);

            return new PagedResponse<ProjectListItemReadModel>(
                items,
                page,
                pageSize,
                totalCount,
                totalPages);
        }

        public async Task<Project?> GetProjectOverviewForUserAsync(Guid projectId, string userId, CancellationToken ct)
        {
            return await _kanbanDbContext.Projects
                .AsNoTracking()
                .Where(p => p.Id == projectId &&
                    (p.OwnerUserId == userId || p.Members.Any(m => m.UserId == userId)))
                .FirstOrDefaultAsync(ct);
        }

        public async Task<Project?> GetByIdForOwnedProjectAsync(Guid projectId, string userId, CancellationToken ct)
        {
            return await _kanbanDbContext.Projects
                .Where(p => p.Id == projectId && p.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }

        public void SetOriginalXmin(Project project, uint version)
        {
            _kanbanDbContext.Entry(project)
                .Property(p => p.Version)
                .OriginalValue = version;
        }

        public async Task<bool> IsProjectOwnerAsync(Guid projectId, string userId, CancellationToken ct) 
            => await _kanbanDbContext.Projects.AsNoTracking().AnyAsync(p => p.Id == projectId && p.OwnerUserId == userId, ct);

        public async Task<bool> CanAccessProjectAsync(Guid projectId, string userId, CancellationToken ct)
        {
            return await _kanbanDbContext.Projects
                .AsNoTracking()
                .AnyAsync(p =>
                    p.Id == projectId &&
                    (p.OwnerUserId == userId ||
                        p.Members.Any(m => m.UserId == userId && m.IsActive)),
                    ct);
        }
    
        public async Task<(bool Exists, bool IsActive)> GetProjectStatusAsync(Guid projectId, CancellationToken ct)
        {
            var result = await _kanbanDbContext.Projects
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
            return await _kanbanDbContext.Projects
                .Include(p => p.Members)
                .Where(p => p.Id == projectId && p.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }

        public async Task<Project?> GetByIdForOwnedProjectWithMembersNoTrackingAsync(
            Guid projectId,
            string userId,
            CancellationToken ct)
        {
            return await _kanbanDbContext.Projects
                .AsNoTracking()
                .Include(p => p.Members)
                .Where(p => p.Id == projectId && p.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }

        public async Task<PagedResponse<ProjectDetailsDto>> GetAllProjectsAsync(int page, int pageSize, CancellationToken ct)
        {
            var projectsQuery = _kanbanDbContext.Projects
                .AsNoTracking();

            var totalCount = await projectsQuery.CountAsync(ct);
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

            var projectsList = await projectsQuery
                .OrderBy(p => p.Name)
                .ThenBy(p => p.OwnerUserId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(p => new {
                    p.Id,
                    p.Name,
                    p.OwnerUserId,
                    p.IsActive
                })
                .ToListAsync(ct);

            var ownerIds = projectsList
                .Select(p => p.OwnerUserId)
                .Distinct()
                .ToHashSet();

            var ownerDetailsById = await _appDbContext.Users
                .AsNoTracking()
                .Where(u => ownerIds.Contains(u.Id))
                .Select(u => new {
                    u.Id,
                    u.Email,
                    u.UserName,
                    u.DisplayName,
                    u.IsActive
                })
                .ToDictionaryAsync(u => u.Id, ct);

            var items = projectsList
                .Select(p =>
                {
                    ownerDetailsById.TryGetValue(p.OwnerUserId, out var owner);

                    return new ProjectDetailsDto(
                        ProjectId: p.Id,
                        ProjectName: p.Name,
                        OwnerId: p.OwnerUserId,
                        OwnerEmail: owner?.Email,
                        OwnerUserName: owner?.UserName,
                        OwnerDisplayName: owner?.DisplayName,
                        IsActive: p.IsActive,
                        OwnerIsActive: owner?.IsActive
                    );
                })
                .ToList();

            return new PagedResponse<ProjectDetailsDto>(
                Items: items,
                Page: page,
                PageSize: pageSize,
                TotalCount: totalCount,
                TotalPages: totalPages
            );
        }

        public async Task<Project?> GetProjectWithMembersAsync(Guid projectId, CancellationToken ct)
        {
            return await _kanbanDbContext.Projects
                .Include(p => p.Members)
                .Where(p => p.Id == projectId)
                .FirstOrDefaultAsync(ct);
        }

        public async Task<Project?> GetProjectOverviewAsync(Guid projectId, CancellationToken ct)
        {
            return await _kanbanDbContext.Projects
                .Where(p => p.Id == projectId)
                .FirstOrDefaultAsync(ct);
        }

        public async Task<IReadOnlyList<ActiveOwnedProjectDto>> GetActiveProjectsOwnedByUserAsync(string userId, CancellationToken ct)
        {
            return await _kanbanDbContext.Projects
                .AsNoTracking()
                .Where(p => p.OwnerUserId == userId && p.IsActive)
                .OrderBy(p => p.Name)
                .Select(p => new ActiveOwnedProjectDto(p.Id, p.Name))
                .ToListAsync(ct);
        }
    }
}
