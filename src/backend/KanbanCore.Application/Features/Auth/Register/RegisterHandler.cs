using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Auth.Common;

namespace KanbanCore.Application.Features.Auth.Register
{
    public sealed class RegisterHandler
    {
        private readonly IAuthService _authService;
        private readonly IUserProfileService _userProfileService;
        private readonly IJwtTokenService _jwt;
        private readonly IAuthTransaction _authTransaction;
        private readonly IRefreshTokenService _refreshTokenService;

        public RegisterHandler(
            IAuthService authService,
            IUserProfileService userProfileService,
            IJwtTokenService jwt,
            IAuthTransaction authTransaction,
            IRefreshTokenService refreshTokenService)
        {
            _authService = authService;
            _userProfileService = userProfileService;
            _jwt = jwt;
            _authTransaction = authTransaction;
            _refreshTokenService = refreshTokenService;
        }

        public async Task<RegisterSessionResult> HandlerAsync(RegisterRequest request, CancellationToken ct = default)
        {
            var email = request.Email.Trim();
            var username = request.Username.Trim();

            if (!ValidationHelper.IsValidEmail(email))
                throw new InvalidInputException("Invalid Email");

            if (!ValidationHelper.IsValidUsername(username))
                throw new InvalidInputException("Invalid Username");

            var existingEmail = await _authService.EmailExistAsync(email);
            if (existingEmail)
                throw new IdentityConflictException("Unable to complete registration.");

            var existingUsername = await _authService.UsernameExistAsync(username);
            if (existingUsername)
                throw new IdentityConflictException("Unable to complete registration.");

            var cleanedRequest = new RegisterRequest(email, username, request.Password);
            string? createdUserId = null;

            return await _authTransaction.ExecuteAsync(async transactionCt =>
            {
                createdUserId = await _authService.CreateUserWithDefaultRoleAsync(cleanedRequest);
                var userRoles = await _userProfileService.GetUserRolesAsync(createdUserId);
                var auth = await _jwt.CreateTokenAsync(
                    createdUserId,
                    cleanedRequest.Email,
                    cleanedRequest.Username,
                    userRoles);
                var refreshToken = await _refreshTokenService.CreateAsync(createdUserId, transactionCt);

                return new RegisterSessionResult(auth, refreshToken);
            }, async verificationCt => createdUserId is not null &&
                await _authService.RegisteredUserMatchesAsync(createdUserId, email, username),
                ct);
        }
    }
}
