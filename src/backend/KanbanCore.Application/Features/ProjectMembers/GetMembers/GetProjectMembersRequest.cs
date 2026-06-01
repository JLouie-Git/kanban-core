using KanbanCore.Application.Common.Constants;

namespace KanbanCore.Application.Features.ProjectMembers.GetMembers
{
    public sealed record GetProjectMembersRequest(
        string? Search = null,
        string Status = MemberStatusFilterConstants.All,
        int Page = 1,
        int PageSize = 20
    );
}
