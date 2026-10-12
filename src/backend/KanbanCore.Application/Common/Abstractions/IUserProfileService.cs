using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.ChangeEmail;
using KanbanCore.Application.Features.Me.Update;

namespace KanbanCore.Application.Common.Abstractions
{
    public interface IUserProfileService
    {
        Task<GetMyProfileResponse> GetByIdAsync(string userId, CancellationToken ct);

        Task UpdateProfileByIdAsync(UpdateMyProfileRequest request, string userId, CancellationToken ct);

        Task ChangeMyPasswordAsync(ChangeMyPasswordRequest request, string userId, CancellationToken ct);

        Task ChangeMyEmailAsync(
            ChangeMyEmailRequest request,
            string userId,
            CancellationToken ct);

        Task<IList<string>> GetUserRolesAsync(string userId);
    }
}
