using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Persistence;
using KanbanCore.Infrastructure.Identity.Constants;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Runtime.CompilerServices;

namespace KanbanCore.Infrastructure.Repositories
{
    public sealed class ProjectMemberRepository : IProjectMemberRepository
    {
        private readonly KanbanDbContext _kanbanDbContext;
        private readonly AppDbContext _appDbContext;

        public ProjectMemberRepository(KanbanDbContext kanbanDbContext, AppDbContext appDbContext)
        {
            _kanbanDbContext = kanbanDbContext;
            _appDbContext = appDbContext;
        }

        public async Task<PagedResponse<ProjectMemberDto>> GetProjectMembersAsync(
            Guid projectId,
            int page,
            int pageSize,
            bool includeInactive,
            CancellationToken ct)
        {
            var baseQuery = _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.ProjectId == projectId);

            if (!includeInactive)
            {
                baseQuery = baseQuery.Where(pm => pm.IsActive);
            }

            var totalCount = await baseQuery.CountAsync(ct);
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

            var members = await baseQuery
                .OrderByDescending(pm => pm.JoinedAt)
                .ThenBy(pm => pm.UserId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

            var userIds = members
                .Select(m => m.UserId)
                .Distinct()
                .ToList();

            var users = await _appDbContext.Users
                .AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new
                {
                    u.Id,
                    u.DisplayName,
                    u.UserName,
                    u.Email
                })
                .ToDictionaryAsync(u => u.Id, ct);

            var items = members
                .Select(pm =>
                {
                    users.TryGetValue(pm.UserId, out var user);
                    return new ProjectMemberDto(
                        pm.UserId,
                        user?.DisplayName,
                        user?.UserName ?? string.Empty,
                        user?.Email ?? string.Empty,
                        pm.JoinedAt,
                        pm.IsActive
                    );
                })
                .ToList();

            return new PagedResponse<ProjectMemberDto>(
                items,
                page,
                pageSize,
                totalCount,
                totalPages
            );
        }

        public async Task<Dictionary<string, int>> GetJoinedProjectCountsAsync(
            IReadOnlyCollection<string> userIds,
            CancellationToken ct)
        {
            if (userIds.Count == 0)
                return new Dictionary<string, int>();

            return await _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.IsActive && userIds.Contains(pm.UserId))
                .Join(
                    _kanbanDbContext.Projects.AsNoTracking().Where(p => p.IsActive),
                    pm => pm.ProjectId,
                    p => p.Id,
                    (pm, p) => new { pm.UserId, pm.ProjectId, p.OwnerUserId }
                )
                .Where(x => x.OwnerUserId != x.UserId)
                .GroupBy(x => x.UserId)
                .Select(g => new
                {
                    UserId = g.Key,
                    Count = g.Select(x => x.ProjectId).Distinct().Count()
                })
                .ToDictionaryAsync(x => x.UserId, x => x.Count, ct);
        }

        public async Task<List<string>> GetUserIdsNotCurrentlyActiveMembersAsync(
            Guid projectId, 
            IReadOnlyCollection<string> userIds, 
            CancellationToken ct)
        {
            var requestedIds = userIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct()
                .ToHashSet();

            if (requestedIds.Count == 0)
                return new List<string>();

            var existingMemberIds = await _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.ProjectId == projectId &&
                     pm.IsActive &&
                     requestedIds.Contains(pm.UserId))
                .Select(pm => pm.UserId)
                .ToListAsync(ct);

            return requestedIds
                .Except(existingMemberIds)
                .ToList();
        }

        public async Task<bool> IsProjectMember(Guid projectId, string userId, CancellationToken ct)
        {
            return await _kanbanDbContext.ProjectMembers
                .AnyAsync(pm => 
                    pm.ProjectId == projectId && 
                    pm.UserId == userId && 
                    pm.IsActive, ct
                );
        }

        public async Task<int> GetJoinedProjectCountsAsync(string userId, CancellationToken ct)
        {
            return await _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.UserId == userId && pm.IsActive)
                .Join(
                    _kanbanDbContext.Projects.AsNoTracking().Where(p => p.IsActive),
                    pm => pm.ProjectId,
                    p => p.Id,
                    (pm, p) => new { pm.UserId, pm.ProjectId, p.OwnerUserId }
                )
                .Where(x => x.OwnerUserId != x.UserId)
                .Select(x => x.ProjectId)
                .Distinct()
                .CountAsync(ct);
        }
    }
}
