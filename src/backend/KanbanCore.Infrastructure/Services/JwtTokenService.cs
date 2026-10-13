using Microsoft.Extensions.Configuration;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace KanbanCore.Infrastructure.Services
{
    public class JwtTokenService : IJwtTokenService
    {
        private const int AccessTokenLifetimeMinutes = 5;

        private readonly SigningCredentials _signingCredentials;
        private readonly string _issuer;
        private readonly string _audience;
        private readonly UserManager<ApplicationUser> _users;

        public JwtTokenService(IConfiguration config, UserManager<ApplicationUser> users)
        {
            _users = users;
            var jwt = config.GetSection("Jwt");
            var key = GetRequiredValue(jwt, "Key");
            _issuer = GetRequiredValue(jwt, "Issuer");
            _audience = GetRequiredValue(jwt, "Audience");

            var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
            _signingCredentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);
        }

        public async Task<AuthResponse> CreateTokenAsync(
            string userId,
            string email,
            string userName,
            IEnumerable<string> roles)
        {
            var user = await _users.FindByIdAsync(userId)
                ?? throw new UnauthorizedAccessException("Invalid user.");
            return await CreateTokenAsync(userId, email, userName, roles, user.SecurityStamp!);
        }

        public Task<AuthResponse> CreateTokenAsync(
            string userId,
            string email,
            string userName,
            IEnumerable<string> roles,
            string securityStamp)
        {
            var claims = new List<Claim>
            {
                new(JwtRegisteredClaimNames.Sub, userId),
                new(JwtRegisteredClaimNames.Email, email),
                new(ClaimTypes.NameIdentifier, userId),
                new(ClaimTypes.Name, userName),
                new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new(AccessTokenCredentialVersion.ClaimType, AccessTokenCredentialVersion.Create(userId, securityStamp))
            };

            claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));

            var expires = DateTime.UtcNow.AddMinutes(AccessTokenLifetimeMinutes);

            var token = new JwtSecurityToken(
                issuer: _issuer,
                audience: _audience,
                claims: claims,
                expires: expires,
                signingCredentials: _signingCredentials);

            return Task.FromResult(new AuthResponse(new JwtSecurityTokenHandler().WriteToken(token), expires));
        }

        private static string GetRequiredValue(IConfigurationSection section, string key)
        {
            var value = section[key];
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException($"JWT {key} is not configured.");

            return value;
        }
    }
}
