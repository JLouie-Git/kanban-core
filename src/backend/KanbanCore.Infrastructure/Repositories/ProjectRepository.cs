using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Features.Admin.Projects.GetStatistics;
using KanbanCore.Application.Features.Admin.Projects.Lookup;
using KanbanCore.Application.Features.Admin.Users.Deactivate;
using KanbanCore.Application.Features.Me.GetDashboardProjectLookup;
using KanbanCore.Application.Features.Me.GetDashboardProjects;
using KanbanCore.Application.Features.Projects.GetDetails;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Application.Features.Projects.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Services;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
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
            bool ownedByMe,
            bool? isActive,
            string? search,
            CancellationToken ct)
        {
            var baseQuery = _kanbanDbContext.Projects.AsNoTracking();
            if (ownedByMe) {
                baseQuery = baseQuery.Where(p => p.OwnerUserId == userId &&
                    p.Members.Any(m => m.UserId == userId && m.IsActive));
            } else {
                baseQuery = baseQuery.Where(p => p.OwnerUserId == userId ||
                    p.Members.Any(m => m.UserId == userId));
            }

            if (isActive.HasValue) {
                baseQuery = baseQuery.Where(project => project.IsActive == isActive.Value);
            }

            var trimmedSearch = search?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmedSearch)) {
                baseQuery = await ApplyProjectSearchAsync(baseQuery, trimmedSearch, ct);
            }

            var projectCount = baseQuery.GroupBy(_ => 1).Select(group => group.Count());

            var projectPage = baseQuery
                .OrderByDescending(p => p.IsActive)
                .ThenByDescending(p => p.UpdatedAt)
                .ThenBy(p => p.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize);

            var rows = await (
                from count in projectCount
                from project in projectPage.DefaultIfEmpty()
                orderby project.IsActive descending, project.UpdatedAt descending, project.Id
                select new
                {
                    TotalCount = count,
                    Item = project == null ? null : new ProjectListItemReadModel(
                        project.Id,
                        project.Name,
                        project.Description,
                        project.IsActive,
                        project.UpdatedAt,
                        project.Boards.Count,
                        project.Members.Count(member => member.IsActive))
                })
                .ToListAsync(ct);

            var totalCount = rows.FirstOrDefault()?.TotalCount ?? 0;
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);
            var items = rows.Select(row => row.Item).OfType<ProjectListItemReadModel>().ToList();

            return new PagedResponse<ProjectListItemReadModel>(
                items,
                page,
                pageSize,
                totalCount,
                totalPages);
        }

        public async Task<IReadOnlyList<DashboardProjectDto>> GetRecentProjectsForActiveMemberAsync(
            string userId, int limit, CancellationToken ct)
        {
            var projects = await _kanbanDbContext.Projects
                .AsNoTracking()
                .Where(project => project.Members.Any(member => member.UserId == userId && member.IsActive))
                .OrderByDescending(project => project.UpdatedAt)
                .ThenBy(project => project.Id)
                .Take(limit)
                .Select(project => new
                {
                    project.Id,
                    project.Name,
                    project.IsActive,
                    project.OwnerUserId,
                    ActiveBoardCount = project.IsActive ? project.Boards.Count(board => board.IsActive) : (int?)null,
                    ActiveMemberCount = project.IsActive ? project.Members.Count(member => member.IsActive) : (int?)null
                })
                .ToListAsync(ct);

            if (projects.Count == 0)
                return [];

            var ownerIds = projects.Select(project => project.OwnerUserId).Distinct().ToArray();
            var owners = await _appDbContext.Users
                .AsNoTracking()
                .Where(user => ownerIds.Contains(user.Id))
                .Select(user => new ProjectOwnerResponse(user.Id, user.DisplayName, user.UserName, user.Email))
                .ToDictionaryAsync(owner => owner.UserId, ct);

            return projects.Select(project => new DashboardProjectDto(
                project.Id,
                project.Name,
                project.IsActive,
                owners.GetValueOrDefault(project.OwnerUserId) ?? new ProjectOwnerResponse(project.OwnerUserId, null, null, null),
                project.ActiveBoardCount,
                project.ActiveMemberCount)).ToList();
        }

        public async Task<PagedResponse<DashboardProjectLookupDto>> GetDashboardProjectLookupAsync(
            string userId, string? search, int page, int pageSize, bool recentFirst, CancellationToken ct)
        {
            var projectsQuery = _kanbanDbContext.Projects
                .AsNoTracking()
                .Where(project => project.IsActive &&
                    (project.OwnerUserId == userId ||
                        project.Members.Any(member => member.UserId == userId && member.IsActive)));

            var trimmedSearch = search?.Trim();
            if (!string.IsNullOrEmpty(trimmedSearch))
            {
                var escapedSearch = trimmedSearch.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
                var pattern = $"%{escapedSearch}%";
                projectsQuery = projectsQuery.Where(project => EF.Functions.ILike(project.Name, pattern, @"\"));
            }

            var totalCount = await projectsQuery.CountAsync(ct);
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);
            if (page > totalPages)
                return new PagedResponse<DashboardProjectLookupDto>([], page, pageSize, totalCount, totalPages);

            IOrderedQueryable<Project> orderedProjects;
            if (recentFirst)
                orderedProjects = projectsQuery.OrderByDescending(project => project.UpdatedAt).ThenBy(project => project.Id);
            else
                orderedProjects = projectsQuery.OrderBy(project => project.Name).ThenBy(project => project.Id);

            var items = await orderedProjects
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(project => new DashboardProjectLookupDto(project.Id, project.Name))
                .ToListAsync(ct);

            return new PagedResponse<DashboardProjectLookupDto>(items, page, pageSize, totalCount, totalPages);
        }

        public Task<Project?> GetProjectOverviewForUserAsync(Guid projectId, string userId, CancellationToken ct)
        {
            return _kanbanDbContext.Projects
                .AsNoTracking()
                .Include(p => p.Members.Where(m => m.UserId == userId))
                .Where(p => p.Id == projectId &&
                    (p.OwnerUserId == userId || p.Members.Any(m => m.UserId == userId)))
                .FirstOrDefaultAsync(ct);
        }

        public Task<Project?> GetByIdForOwnedProjectAsync(Guid projectId, string userId, CancellationToken ct)
        {
            return _kanbanDbContext.Projects
                .Where(p => p.Id == projectId && p.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }

        public void SetOriginalXmin(Project project, uint version)
        {
            _kanbanDbContext.Entry(project)
                .Property(p => p.Version)
                .OriginalValue = version;
        }

        public Task<ProjectAccessReadModel?> GetProjectAccessAsync(Guid projectId, string userId, CancellationToken ct)
            => _kanbanDbContext.Projects.AsNoTracking()
                .Where(project => project.Id == projectId &&
                    (project.OwnerUserId == userId || project.Members.Any(member => member.UserId == userId && member.IsActive)))
                .Select(project => new ProjectAccessReadModel(project.IsActive, project.OwnerUserId == userId))
                .SingleOrDefaultAsync(ct);

        public Task<bool> IsProjectOwnerAsync(Guid projectId, string userId, CancellationToken ct)
        {
            return _kanbanDbContext.Projects
                .AsNoTracking()
                .AnyAsync(p => p.Id == projectId && p.OwnerUserId == userId, ct);
        }

        public Task<bool> CanAccessProjectAsync(Guid projectId, string userId, CancellationToken ct)
        {
            return _kanbanDbContext.Projects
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

        public Task<Project?> GetByIdForOwnedProjectWithMembersAsync(
            Guid projectId,
            string userId,
            CancellationToken ct)
        {
            return _kanbanDbContext.Projects
                .Include(p => p.Members)
                .Where(p => p.Id == projectId && p.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }

        public Task<Project?> GetByIdForOwnedProjectWithMembersNoTrackingAsync(
            Guid projectId,
            string userId,
            CancellationToken ct)
        {
            return _kanbanDbContext.Projects
                .AsNoTracking()
                .Include(p => p.Members)
                .Where(p => p.Id == projectId && p.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }

        public async Task<ProjectStatisticsDto> GetProjectStatisticsAsync(CancellationToken ct)
        {
            var statistics = await _kanbanDbContext.Projects
                .AsNoTracking()
                .GroupBy(_ => 1)
                .Select(projects => new ProjectStatisticsDto(
                    projects.LongCount(),
                    projects.LongCount(project => project.IsActive),
                    projects.LongCount(project => !project.IsActive)))
                .SingleOrDefaultAsync(ct);

            return statistics ?? new ProjectStatisticsDto(0, 0, 0);
        }

        public Task<Dictionary<DateOnly, long>> CountProjectCreationsByPeriodAsync(
            DateTime startUtc, DateTime endUtc, HistoryDateRange range, CancellationToken ct)
        {
            var groupByMonth = range != HistoryDateRange.Past5Years;
            var groupByDay = range == HistoryDateRange.Last30Days;

            // Npgsql extracts date parts from timestamptz in UTC, independent of the session time zone.
            return _kanbanDbContext.Projects.AsNoTracking()
                .Where(project => project.CreatedAt >= startUtc && project.CreatedAt < endUtc)
                .GroupBy(project => new
                {
                    project.CreatedAt.Year,
                    Month = groupByMonth ? project.CreatedAt.Month : 1,
                    Day = groupByDay ? project.CreatedAt.Day : 1
                })
                .Select(group => new { group.Key.Year, group.Key.Month, group.Key.Day, Count = group.LongCount() })
                .ToDictionaryAsync(
                    period => new DateOnly(period.Year, period.Month, period.Day),
                    period => period.Count,
                    ct);
        }

        public async Task<PagedResponse<ProjectDetailsDto>> GetAllProjectsAsync(
            string? search,
            bool? isActive,
            string? ownerId,
            int page,
            int pageSize,
            CancellationToken ct)
        {
            var projectsQuery = _kanbanDbContext.Projects
                .AsNoTracking();

            if (isActive.HasValue)
                projectsQuery = projectsQuery.Where(p => p.IsActive == isActive.Value);

            var trimmedOwnerId = ownerId?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmedOwnerId))
                projectsQuery = projectsQuery.Where(p => p.OwnerUserId == trimmedOwnerId);

            var trimmedSearch = search?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmedSearch))
            {
                projectsQuery = await ApplyProjectSearchAsync(projectsQuery, trimmedSearch, ct);
            }

            var totalCount = await projectsQuery.CountAsync(ct);
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

            var projectsList = await projectsQuery
                .OrderByDescending(p => p.IsActive)
                .ThenByDescending(p => p.UpdatedAt)
                .ThenBy(p => p.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(p => new {
                    p.Id,
                    p.Name,
                    p.Description,
                    p.OwnerUserId,
                    p.IsActive,
                    p.StartDate,
                    p.EndDate,
                    p.CreatedAt,
                    p.UpdatedAt,
                    p.DeactivatedAt,
                    BoardCount = p.Boards.Count,
                    MemberCount = p.Members.Count,
                    ActiveMemberCount = p.Members.Count(m => m.IsActive)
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
                        Description: p.Description,
                        OwnerId: p.OwnerUserId,
                        OwnerEmail: owner?.Email,
                        OwnerUserName: owner?.UserName,
                        OwnerDisplayName: owner?.DisplayName,
                        IsActive: p.IsActive,
                        OwnerIsActive: owner?.IsActive,
                        StartDate: p.StartDate,
                        EndDate: p.EndDate,
                        CreatedAt: p.CreatedAt,
                        UpdatedAt: p.UpdatedAt,
                        DeactivatedAt: p.DeactivatedAt,
                        BoardCount: p.BoardCount,
                        MemberCount: p.MemberCount,
                        ActiveMemberCount: p.ActiveMemberCount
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

        public async Task<PagedResponse<ProjectLookupDto>> GetProjectLookupAsync(
            string? search,
            int page,
            int pageSize,
            CancellationToken ct)
        {
            var projectsQuery = _kanbanDbContext.Projects
                .AsNoTracking()
                .Where(p => p.IsActive);

            var trimmedSearch = search?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmedSearch))
            {
                var normalizedSearch = NameNormalizer.Normalize(trimmedSearch);
                projectsQuery = projectsQuery.Where(p => p.NormalizedName.Contains(normalizedSearch));
            }

            var totalCount = await projectsQuery.CountAsync(ct);
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

            var items = await projectsQuery
                .OrderBy(p => p.Name)
                .ThenBy(p => p.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(p => new ProjectLookupDto(
                    p.Id,
                    p.Name))
                .ToListAsync(ct);

            return new PagedResponse<ProjectLookupDto>(
                items,
                page,
                pageSize,
                totalCount,
                totalPages);
        }

        public async Task<ProjectDetailsDto?> GetProjectDetailsAsAdminAsync(Guid projectId, CancellationToken ct)
        {
            var project = await _kanbanDbContext.Projects
                .AsNoTracking()
                .Where(p => p.Id == projectId)
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    p.Description,
                    p.OwnerUserId,
                    p.IsActive,
                    p.StartDate,
                    p.EndDate,
                    p.CreatedAt,
                    p.UpdatedAt,
                    p.DeactivatedAt,
                    BoardCount = p.Boards.Count,
                    MemberCount = p.Members.Count,
                    ActiveMemberCount = p.Members.Count(m => m.IsActive)
                })
                .FirstOrDefaultAsync(ct);

            if (project is null)
                return null;

            var owner = await _appDbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == project.OwnerUserId)
                .Select(u => new
                {
                    u.Email,
                    u.UserName,
                    u.DisplayName,
                    u.IsActive
                })
                .FirstOrDefaultAsync(ct);

            return new ProjectDetailsDto(
                ProjectId: project.Id,
                ProjectName: project.Name,
                Description: project.Description,
                OwnerId: project.OwnerUserId,
                OwnerEmail: owner?.Email,
                OwnerUserName: owner?.UserName,
                OwnerDisplayName: owner?.DisplayName,
                IsActive: project.IsActive,
                OwnerIsActive: owner?.IsActive,
                StartDate: project.StartDate,
                EndDate: project.EndDate,
                CreatedAt: project.CreatedAt,
                UpdatedAt: project.UpdatedAt,
                DeactivatedAt: project.DeactivatedAt,
                BoardCount: project.BoardCount,
                MemberCount: project.MemberCount,
                ActiveMemberCount: project.ActiveMemberCount);
        }

        public Task<Project?> GetProjectWithMembersAsync(Guid projectId, CancellationToken ct)
        {
            return _kanbanDbContext.Projects
                .Include(p => p.Members)
                .Where(p => p.Id == projectId)
                .FirstOrDefaultAsync(ct);
        }

        public Task<Project?> GetProjectOverviewAsync(Guid projectId, CancellationToken ct)
        {
            return _kanbanDbContext.Projects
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

        private async Task<IQueryable<Project>> ApplyProjectSearchAsync(
            IQueryable<Project> projectsQuery,
            string search,
            CancellationToken ct)
        {
            var normalizedSearch = NameNormalizer.Normalize(search);
            var normalizedUserSearch = UserSearchNormalizer.Normalize(search);
            var matchingOwnerIds = await _appDbContext.Users
                .AsNoTracking()
                .Where(u =>
                    (u.DisplayName != null && u.DisplayName.ToUpper().Contains(normalizedUserSearch)) ||
                    (u.NormalizedUserName != null && u.NormalizedUserName.Contains(normalizedUserSearch)) ||
                    (u.NormalizedEmail != null && u.NormalizedEmail.Contains(normalizedUserSearch)))
                .Select(u => u.Id)
                .ToListAsync(ct);

            return projectsQuery.Where(p =>
                p.NormalizedName.Contains(normalizedSearch) ||
                p.Description.ToUpper().Contains(normalizedUserSearch) ||
                p.OwnerUserId.ToUpper().Contains(normalizedUserSearch) ||
                matchingOwnerIds.Contains(p.OwnerUserId));
        }
    }
}
