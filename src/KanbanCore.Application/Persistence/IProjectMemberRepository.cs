using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;

namespace KanbanCore.Application.Persistence
{
    public interface IProjectMemberRepository
    {
        Task<PagedResponse<ProjectMemberDto>> GetProjectMembersAsync(
            Guid projectId,
            int page,
            int pageSize,
            bool includeInactive,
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
    }
}
