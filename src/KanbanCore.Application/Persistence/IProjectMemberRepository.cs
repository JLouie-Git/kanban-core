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
            CancellationToken ct);
    }
}
