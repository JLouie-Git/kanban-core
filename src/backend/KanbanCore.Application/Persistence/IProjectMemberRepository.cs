using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Persistence
{
    public interface IProjectMemberRepository
    {
        Task<PagedResponse<ProjectMemberReadModel>> GetProjectMembersAsync(
            Guid projectId,
            int page,
            int pageSize,
            bool includeInactive,
            string? search,
            CancellationToken ct);

        Task<Dictionary<string, int>> GetJoinedProjectCountsAsync(
            IReadOnlyCollection<string> userIds,
            CancellationToken ct);

        Task<List<string>> GetUserIdsNotCurrentlyActiveMembersAsync(
            Guid projectId,
            IReadOnlyCollection<string> userIds, 
            CancellationToken ct);

        Task<bool> IsProjectMember(
            Guid projectId,
            string userId,
            CancellationToken ct);

        Task<int> GetJoinedProjectCountsAsync(
            string userId, 
            CancellationToken ct);

        Task<bool> AddMemberIfWithinProjectLimitAsync(
            Project project,
            string userId,
            int maxProjects,
            CancellationToken ct);

        Task<bool> RejoinMemberIfWithinProjectLimitAsync(
            Project project,
            string userId,
            int maxProjects,
            CancellationToken ct);
    }
}
