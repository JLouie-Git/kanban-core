using KanbanCore.Application.Features.Auth.Common;

namespace KanbanCore.Application.Common.Abstractions
{
    public interface IJwtTokenService
    {
        Task<AuthResponse> CreateTokenAsync(string userId, string email, string userName, IEnumerable<string> roles);
    }
}
