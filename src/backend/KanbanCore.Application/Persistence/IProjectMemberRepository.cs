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
            int page,
            int pageSize,
            bool? isActive,
            string? search,
            CancellationToken ct);

        Task<HashSet<string>> GetUserIdsAtProjectLimitAsync(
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

        Task<bool> HasReachedProjectLimitAsync(
            string userId, 
            CancellationToken ct);

        // Recording runs inside the guarded transaction against each attempt's Project.
        // Supply both callback and stable activity ID for exact commit verification.
        Task<bool> AddMemberIfWithinProjectLimitAsync(
            Project project,
            string userId,
            CancellationToken ct,
            Action<Project>? recordActivity = null,
            Guid? activityId = null);

        Task<bool> RejoinMemberIfWithinProjectLimitAsync(
            Project project,
            string userId,
            CancellationToken ct,
            Action<Project>? recordActivity = null,
            Guid? activityId = null);

        // Recording receives the successful attempt's Project and previous owner ID.
        // Supply both callback and stable activity ID for atomic recording and commit verification.
        Task TransferOwnershipWithDemotedOwnerLimitAsync(
            Project project,
            string newOwnerId,
            bool transferAsAdmin,
            CancellationToken ct,
            Action<Project, string>? recordActivity = null,
            Guid? activityId = null);

        // Recording runs against each attempt's Project, before its transactional save.
        // Supply both callback and stable activity ID to enable exact commit verification.
        Task<bool> ReactivateProjectWithMemberLimitAsync(
            Project project,
            CancellationToken ct,
            Action<Project>? recordActivity = null,
            Guid? activityId = null);
    }
}
