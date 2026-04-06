using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Application.Features.Me.ChangePassword
{
    public sealed class ChangeMyPasswordHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserProfileService _userProfileService;

        public ChangeMyPasswordHandler(ICurrentUser currentUser, IUserProfileService userProfileService)
        {
            _currentUser = currentUser;
            _userProfileService = userProfileService;
        }

        public async Task HandleAsync(ChangeMyPasswordRequest request, CancellationToken ct)
        {
            var userId = _currentUser.UserId;

            await _userProfileService.ChangeMyPasswordAsync(request, userId, ct);
        }
    }
}
