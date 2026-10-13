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

            await ValidateRegistrationAsync(email, username);

            var cleanedRequest = new RegisterRequest(email, username, request.Password);
            string? createdUserId = null;

            // Create the account and session within the registration transaction.
            async Task<RegisterSessionResult> CreateRegistrationSessionAsync(CancellationToken transactionCt)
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
            }

            // Confirm the created account after an uncertain transaction commit.
            async Task<bool> VerifyRegistrationCommittedAsync(CancellationToken verificationCt)
                => createdUserId is not null &&
                    await _authService.RegisteredUserMatchesAsync(createdUserId, email, username);

            return await _authTransaction.ExecuteAsync(
                operation: CreateRegistrationSessionAsync,
                verifySucceeded: VerifyRegistrationCommittedAsync,
                ct);
        }

        private async Task ValidateRegistrationAsync(string email, string username)
        {
            if (!ValidationHelper.IsValidEmail(email))
                throw new InvalidInputException("Invalid Email");

            if (!ValidationHelper.IsValidUsername(username))
                throw new InvalidInputException("Invalid Username");

            var emailExists = await _authService.EmailExistAsync(email);
            if (emailExists)
                throw new IdentityConflictException("Unable to complete registration.");

            var usernameExists = await _authService.UsernameExistAsync(username);
            if (usernameExists)
                throw new IdentityConflictException("Unable to complete registration.");
        }
    }
}
