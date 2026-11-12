using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Admin.Common;

namespace KanbanCore.Application.Features.Admin.Users.GetStatistics
{
    public sealed class GetUserAccountStatisticsHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;

        public GetUserAccountStatisticsHandler(ICurrentUser currentUser, IUserService userService)
        {
            _currentUser = currentUser;
            _userService = userService;
        }

        public async Task<UserAccountStatisticsDto> HandleAsync(CancellationToken ct)
        {
            await AdminAccessChecks.EnsureActiveAdminAsync(_userService, _currentUser.UserId, ct);

            return await _userService.GetUserAccountStatisticsAsync(ct);
        }
    }
}
