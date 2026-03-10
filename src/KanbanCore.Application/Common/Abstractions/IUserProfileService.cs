using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.Update;

namespace KanbanCore.Application.Common.Abstractions
{
    public interface IUserProfileService
    {
        Task<GetMyProfileResponse> GetByIdAsync(string userId);

        Task UpdateProfileByIdAsync(UpdateMyProfileRequest request, string userId, CancellationToken ct);

        Task<bool> UsernameExist(string userId, string username, CancellationToken ct);

        Task<bool> EmailExist(string userId, string email, CancellationToken ct);

        Task ChangeMyPassword(ChangeMyPasswordRequest request, string userId);
    }
}
