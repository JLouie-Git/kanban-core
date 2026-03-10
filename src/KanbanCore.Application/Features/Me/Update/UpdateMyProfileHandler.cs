using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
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
                Email: request.Email.Trim(),
                UserName: request.UserName.Trim(),
                DisplayName: request.DisplayName.Trim(),
                PhoneNumber: request.PhoneNumber.Trim(),
                ConcurrencyStamp: request.ConcurrencyStamp
            );

            if (string.IsNullOrWhiteSpace(cleanedRequest.Email))
                throw new ArgumentException("Email is required.", nameof(cleanedRequest.Email));

            if (!ValidationHelper.IsValidEmail(cleanedRequest.Email))
                throw new ArgumentException("Invalid email format.");

            if (string.IsNullOrWhiteSpace(cleanedRequest.UserName))
                throw new ArgumentException("Username is required.", nameof(cleanedRequest.UserName));

            if (!ValidationHelper.IsValidUsername(cleanedRequest.UserName))
                throw new ArgumentException("Invalid username.");

            if (string.IsNullOrWhiteSpace(cleanedRequest.DisplayName))
                throw new ArgumentException("Display name is required.", nameof(cleanedRequest.DisplayName));

            if (string.IsNullOrWhiteSpace(cleanedRequest.PhoneNumber))
                throw new ArgumentException("Phone number is required.", nameof(cleanedRequest.PhoneNumber));

            if (!ValidationHelper.IsValidPhoneNumber(cleanedRequest.PhoneNumber))
                throw new ArgumentException("Invalid phone number.");

            var emailExist = await _userProfileService.EmailExist(userId, cleanedRequest.Email, ct);
            if (emailExist)
                throw new ConflictException("Email is already taken.");

            var usernameExist = await _userProfileService.UsernameExist(userId, cleanedRequest.UserName, ct);
            if (usernameExist)
                throw new ConflictException("Username is already taken.");

            await _userProfileService.UpdateProfileByIdAsync(cleanedRequest, userId, ct);
        }
    }
}
