using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Persistence;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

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
            CancellationToken ct)
        {
            var baseQuery = _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.ProjectId == projectId);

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
    }
}
