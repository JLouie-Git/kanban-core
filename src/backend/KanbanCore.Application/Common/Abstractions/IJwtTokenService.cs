using KanbanCore.Application.Features.Auth.Common;

namespace KanbanCore.Application.Common.Abstractions
{
    public interface IJwtTokenService
    {
        // Registration reads the newly created account's current credential state.
        Task<AuthResponse> CreateTokenAsync(
            string userId,
            string email,
            string userName,
            IEnumerable<string> roles);

        // Login and refresh must use the stamp captured when credentials were validated.
        Task<AuthResponse> CreateTokenAsync(
            string userId,
            string email,
            string userName,
            IEnumerable<string> roles,
            string securityStamp);
    }
}
