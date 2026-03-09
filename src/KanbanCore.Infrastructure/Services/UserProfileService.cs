using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace KanbanCore.Infrastructure.Services
{
    public sealed class UserProfileService : IUserProfileService
    {
        private readonly UserManager<ApplicationUser> _userManager;

        public UserProfileService(UserManager<ApplicationUser> userManager)
        {
            _userManager = userManager;
        }

        public async Task<GetMyProfileResponse?> GetByIdAsync(string userId, CancellationToken ct)
        {
            var result = await _userManager.FindByIdAsync(userId);

            if (result == null)
                return null;

            return new GetMyProfileResponse(
                result.Id,
                result.Email,
                result.UserName,
                result.DisplayName,
                result.PhoneNumber,
                result.ConcurrencyStamp,
                result.IsActive,
                result.CreatedAt,
                result.UpdatedAt
            );
        }
    }
}
