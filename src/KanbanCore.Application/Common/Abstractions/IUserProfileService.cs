using KanbanCore.Application.Features.Me.GetMyProfile;

namespace KanbanCore.Application.Common.Abstractions
{
    public interface IUserProfileService
    {
        Task<GetMyProfileResponse?> GetByIdAsync(string userId, CancellationToken ct);
    }
}
