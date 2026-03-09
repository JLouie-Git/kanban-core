using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Application.Features.Me.GetMyProfile
{
    public sealed class GetMyProfileHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserProfileService _userProfileService;

        public GetMyProfileHandler(ICurrentUser currentUser, IUserProfileService userProfileService)
        {
            _currentUser = currentUser;
            _userProfileService = userProfileService;
        }

        public async Task<GetMyProfileResponse> HandleAsync(CancellationToken ct)
        {
            var userId = _currentUser.UserId;
            var profile = await _userProfileService.GetByIdAsync(userId, ct);

            if (profile == null)
                throw new InvalidOperationException("User not found.");

            return profile;
        }
    }
}
