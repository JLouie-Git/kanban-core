using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Admin.Common;

namespace KanbanCore.Application.Features.Admin.Users.GetStatistics
{
    public sealed class GetUserAccountStatisticsHandler(ICurrentUser currentUser, IUserService userService)
    {
        public async Task<UserAccountStatisticsDto> HandleAsync(CancellationToken ct)
        {
            await AdminAccessChecks.EnsureActiveAdminAsync(userService, currentUser.UserId, ct);

            return await userService.GetUserAccountStatisticsAsync(ct);
        }
    }
}
