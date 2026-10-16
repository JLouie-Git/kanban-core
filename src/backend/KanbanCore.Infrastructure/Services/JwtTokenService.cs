using Microsoft.Extensions.Configuration;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;

namespace KanbanCore.Infrastructure.Services
{
    public class JwtTokenService : IJwtTokenService
    {
        private readonly SigningCredentials _signingCredentials;
        private readonly string _issuer;
        private readonly string _audience;

        public JwtTokenService(IConfiguration config)
        {
            var jwt = config.GetSection("Jwt");
            var key = GetRequiredValue(jwt, "Key");
            _issuer = GetRequiredValue(jwt, "Issuer");
            _audience = GetRequiredValue(jwt, "Audience");

            var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
            _signingCredentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);
        }

        public Task<AuthResponse> CreateTokenAsync(string userId, string email, string userName, IEnumerable<string> roles)
        {
            var claims = new List<Claim>
            {
                new(JwtRegisteredClaimNames.Sub, userId),
                new(JwtRegisteredClaimNames.Email, email),
                new(ClaimTypes.NameIdentifier, userId),
                new(ClaimTypes.Name, userName),
                new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            };

            claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));

            var expires = DateTime.UtcNow.AddMinutes(5);

            var token = new JwtSecurityToken(
                issuer: _issuer,
                audience: _audience,
                claims: claims,
                expires: expires,
                signingCredentials: _signingCredentials
                );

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
