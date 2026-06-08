using KanbanCore.Application.Common.Constants;

namespace KanbanCore.Application.Features.Admin.Projects.GetAll
{
    public sealed record GetAllProjectsRequest(
        string? Search = null,
        string Status = ProjectStatusFilterConstants.All,
        string? OwnerId = null,
        int Page = 1,
        int PageSize = 20
    );
}
