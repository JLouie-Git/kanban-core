using KanbanCore.Application.Common.Constants;

namespace KanbanCore.Application.Features.Admin.Projects.GetMembers
{
    public sealed record GetProjectMembersAsAdminRequest(
        string? Search = null,
        string Status = MemberStatusFilterConstants.All,
        int Page = 1,
        int PageSize = 20
    );
}
