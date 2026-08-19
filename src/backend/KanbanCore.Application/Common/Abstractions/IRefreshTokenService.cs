using KanbanCore.Application.Features.Auth.Common;

namespace KanbanCore.Application.Common.Abstractions
{
    public interface IRefreshTokenService
    {
        Task<string> CreateAsync(string userId, CancellationToken ct = default);

        Task<string> CreateAsync(
            string userId,
            string securityStamp,
            CancellationToken ct = default);

        Task<AuthResponse> RotateAsync(string refreshToken, CancellationToken ct = default);

        Task RevokeAsync(string refreshToken, CancellationToken ct = default);
    }
}
