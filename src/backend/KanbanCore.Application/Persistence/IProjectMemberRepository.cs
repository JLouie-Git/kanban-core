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

        Task<bool> AddMemberIfWithinProjectLimitAsync(
            Project project,
            string userId,
            CancellationToken ct);

        Task<bool> RejoinMemberIfWithinProjectLimitAsync(
            Project project,
            string userId,
            CancellationToken ct);

        Task TransferOwnershipWithDemotedOwnerLimitAsync(
            Project project,
            string newOwnerId,
            bool transferAsAdmin,
            CancellationToken ct);

        Task<bool> ReactivateProjectWithMemberLimitAsync(
            Project project,
            CancellationToken ct);
    }
}
