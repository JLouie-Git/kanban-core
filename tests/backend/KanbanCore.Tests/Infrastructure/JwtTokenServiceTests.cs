using FluentAssertions;
using KanbanCore.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace KanbanCore.Tests.Infrastructure
{
    public class JwtTokenServiceTests
    {
        [Fact]
        public async Task CreateTokenAsync_ShouldIncludeIdentityClaimsAndRoles()
        {
            var config = BuildConfiguration(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "super-secret-key-with-enough-length-12345",
                ["Jwt:Issuer"] = "KanbanApi",
                ["Jwt:Audience"] = "KanbanClient"
            });

            var service = new JwtTokenService(config, null!);

            var result = await service.CreateTokenAsync("user-1", "user@test.com", "test-user", ["User", "Admin"], "private-security-stamp");

            var token = new JwtSecurityTokenHandler().ReadJwtToken(result.Token);

            token.Issuer.Should().Be("KanbanApi");
            token.Audiences.Should().Contain("KanbanClient");
            token.Claims.Should().Contain(x => x.Type == JwtRegisteredClaimNames.Sub && x.Value == "user-1");
            token.Claims.Should().Contain(x => x.Type == JwtRegisteredClaimNames.Email && x.Value == "user@test.com");
            token.Claims.Should().Contain(x => x.Type == ClaimTypes.Name && x.Value == "test-user");
            token.Claims.Should().Contain(x => x.Type == ClaimTypes.Role && x.Value == "User");
            token.Claims.Should().Contain(x => x.Type == ClaimTypes.Role && x.Value == "Admin");
            token.Claims.Should().Contain(x => x.Type == KanbanCore.Infrastructure.Identity.AccessTokenCredentialVersion.ClaimType &&
                x.Value == KanbanCore.Infrastructure.Identity.AccessTokenCredentialVersion.Create("user-1", "private-security-stamp"));
            token.Claims.Should().NotContain(x => x.Value.Contains("private-security-stamp"));
            result.ExpiresAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(4));
            result.ExpiresAt.Should().BeBefore(DateTime.UtcNow.AddMinutes(6));
        }

        [Fact]
        public void Constructor_ShouldThrow_WhenJwtKeyIsMissing()
        {
            var config = BuildConfiguration(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = "KanbanApi",
                ["Jwt:Audience"] = "KanbanClient"
            });

            var act = () => new JwtTokenService(config, null!);

            act.Should().Throw<InvalidOperationException>()
                .WithMessage("JWT Key is not configured.");
        }

        private static IConfiguration BuildConfiguration(Dictionary<string, string?> values)
        {
            return new ConfigurationBuilder()
                .AddInMemoryCollection(values)
                .Build();
        }
    }
}
