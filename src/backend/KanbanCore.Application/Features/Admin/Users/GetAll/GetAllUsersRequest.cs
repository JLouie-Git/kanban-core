using KanbanCore.Application.Common.Constants;

namespace KanbanCore.Application.Features.Admin.Users.GetAll
{
    public sealed record GetAllUsersRequest(
        string? Search = null,
        string Status = UserStatusFilterConstants.All,
        int Page = 1,
        int PageSize = 20
    );
}
