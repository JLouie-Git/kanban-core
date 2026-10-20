using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.ProjectMembers.Common
{
    public interface IProjectAccessService
    {
        Task<Project> GetActiveOwnedProjectWithMembersAsync(
            Guid projectId,
            string requestorUserId,
            CancellationToken ct);
    }
}
