using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Validations;

namespace KanbanCore.Application.Features.Me.Update
{
    public sealed class UpdateMyProfileHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserProfileService _userProfileService;

        public UpdateMyProfileHandler(ICurrentUser currentUser, IUserProfileService userProfileService)
        {
            _currentUser = currentUser;
            _userProfileService = userProfileService;
        }

        public async Task HandleAsync(UpdateMyProfileRequest request, CancellationToken ct)
        {
            var userId = _currentUser.UserId;
            var cleanedRequest = new UpdateMyProfileRequest(
                UserName: request.UserName.Trim(),
                DisplayName: request.DisplayName.Trim(),
                PhoneNumber: request.PhoneNumber.Trim(),
                ConcurrencyStamp: request.ConcurrencyStamp
            );

            ValidateProfileUpdate(cleanedRequest);

            await _userProfileService.UpdateProfileByIdAsync(cleanedRequest, userId, ct);
        }

        private static void ValidateProfileUpdate(UpdateMyProfileRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.UserName))
                throw new ArgumentException("Username is required.", nameof(request.UserName));

            if (!ValidationHelper.IsValidUsername(request.UserName))
                throw new ArgumentException("Invalid username.");

            if (string.IsNullOrWhiteSpace(request.DisplayName))
                throw new ArgumentException("Display name is required.", nameof(request.DisplayName));

            if (string.IsNullOrWhiteSpace(request.PhoneNumber))
                throw new ArgumentException("Phone number is required.", nameof(request.PhoneNumber));

            if (!ValidationHelper.IsValidPhoneNumber(request.PhoneNumber))
                throw new ArgumentException("Invalid phone number.");
        }
    }
}
