using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Persistence
{
    public interface IProjectMemberRepository
    {
        Task<PagedResponse<ProjectMemberReadModel>> GetProjectMembersForActiveMemberAsync(
            Guid projectId,
            int page,
            int pageSize,
            bool? isActive,
            string? search,
            CancellationToken ct);

        Task<PagedResponse<ProjectMemberReadModel>> GetProjectMembersForOwnerAsync(
            Guid projectId,
            int page,
            int pageSize,
            bool? isActive,
            string? search,
            CancellationToken ct);

        Task<PagedResponse<ProjectMemberReadModel>> GetProjectMembersForAdminAsync(
            Guid projectId,
            int page,
            int pageSize,
            bool? isActive,
            string? search,
            CancellationToken ct);

        Task<PagedResponse<ProjectMemberReadModel>> GetOwnerTransferCandidatesAsync(
            Guid projectId,
            string currentOwnerUserId,
            int page,
            int pageSize,
            bool? isActive,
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

        Task TransferOwnershipWithDemotedOwnerLimitAsync(
            Project project,
            string newOwnerId,
            bool transferAsAdmin,
            int maxProjects,
            CancellationToken ct);

        Task ReactivateProjectWithMemberLimitAsync(
            Project project,
            int maxProjects,
            CancellationToken ct);
    }
}
