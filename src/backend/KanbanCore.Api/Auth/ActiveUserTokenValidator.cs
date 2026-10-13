using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace KanbanCore.Api.Auth
{
    public sealed class ActiveUserTokenValidator
    {
        private readonly UserManager<ApplicationUser> _userManager;

        public ActiveUserTokenValidator(UserManager<ApplicationUser> userManager)
        {
            _userManager = userManager;
        }

        public async Task ValidateAsync(ClaimsPrincipal principal)
        {
            var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? principal.FindFirstValue(JwtRegisteredClaimNames.Sub);

            if (string.IsNullOrWhiteSpace(userId))
                throw new UnauthorizedAccessException("Invalid token.");

            var user = await _userManager.FindByIdAsync(userId);
            if (user is null || !user.IsActive)
                throw new UnauthorizedAccessException("User account is inactive.");

            var credentialVersion = principal.FindFirstValue(AccessTokenCredentialVersion.ClaimType);
            if (string.IsNullOrWhiteSpace(user.SecurityStamp) ||
                !string.Equals(
                    credentialVersion,
                    AccessTokenCredentialVersion.Create(user.Id, user.SecurityStamp),
                    StringComparison.Ordinal))
                throw new UnauthorizedAccessException("Invalid token.");
        }
    }
}
