using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Common.Abstractions
{
    public interface IProjectAccessService
    {
        Task<Project> GetActiveOwnedProjectWithMembersAsync(
            Guid projectId,
            string requestorUserId,
            CancellationToken ct);
    }
}
