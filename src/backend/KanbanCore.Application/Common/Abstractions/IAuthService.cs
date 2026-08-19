using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;

namespace KanbanCore.Application.Common.Abstractions
{
    public interface IAuthService
    {
        Task<string> CreateUserWithDefaultRoleAsync(RegisterRequest request);

        Task<LoginUserInfo> VerifyLoginCredentialsAsync(LoginRequest request);

        Task<bool> UsernameExistAsync(string username);

        Task<bool> EmailExistAsync(string email);

        Task<bool> RegisteredUserMatchesAsync(string userId, string email, string username);
    }
}
