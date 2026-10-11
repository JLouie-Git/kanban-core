using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Common;

namespace KanbanCore.Application.Features.Auth.Login
{
    public sealed class LoginHandler
    {
        private readonly IAuthService _authService;
        private readonly IUserProfileService _userProfileService;
        private readonly IJwtTokenService _jwt;

        public LoginHandler(IAuthService authService, IUserProfileService userProfileService, IJwtTokenService jwt)
        {
            _authService = authService;
            _userProfileService = userProfileService;
            _jwt = jwt;
        }

        public async Task<AuthResponse> HandleAsync(LoginRequest request)
        {
            var identifier = request.Identifier.Trim();

            if (string.IsNullOrWhiteSpace(identifier))
                throw new InvalidInputException("Invalid email/username.");

            var cleanedRequest = new LoginRequest(identifier, request.Password);
            var userInfo = await _authService.VerifyLoginCredentialsAsync(cleanedRequest);
            var roles = await _userProfileService.GetUserRolesAsync(userInfo.Id);

            var auth = await _jwt.CreateTokenAsync(
                userInfo.Id,
                userInfo.Email,
                userInfo.UserName,
                roles,
                userInfo.SecurityStamp);
            return auth with { SecurityStamp = userInfo.SecurityStamp };
        }
    }
}
