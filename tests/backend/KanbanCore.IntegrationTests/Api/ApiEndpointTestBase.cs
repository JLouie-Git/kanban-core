using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.IntegrationTests.Fixtures;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api
{
    public abstract class ApiEndpointTestBase : IntegrationTestBase
    {
        protected const string Password = "Password:12345!";
        protected const string ChangedPassword = "Password:67890!";
        protected static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        protected ApiEndpointTestBase(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        protected static HttpClient CreateClient(KanbanApiFactory factory)
            => factory.CreateClient(new()
            {
                AllowAutoRedirect = false,
                BaseAddress = new Uri("https://localhost")
            });

        protected async Task<TestUser> RegisterAsync(HttpClient client)
        {
            var unique = Guid.NewGuid().ToString("N");
            var email = $"user-{unique}@example.test";
            var username = $"user-{unique}"[..16];

            await SeedAccountAsync(email, username);
            var auth = await PostJsonAsync<AuthResponse>(
                client,
                "/api/auth/login",
                new LoginRequest(email, Password));

            var token = new JwtSecurityTokenHandler().ReadJwtToken(auth.Token);
            var userId = token.Claims.FirstOrDefault(x => x.Type == ClaimTypes.NameIdentifier)?.Value
                ?? token.Claims.FirstOrDefault(x => x.Type == JwtRegisteredClaimNames.Sub)?.Value;

            userId.Should().NotBeNullOrWhiteSpace();

            return new TestUser(userId!, email, username, auth.Token);
        }

        // Unrelated endpoint tests need an account fixture, not a dependency on OTP delivery.
        // Keep it unverified to retain email-change and legacy account recovery coverage.
        protected async Task SeedAccountAsync(string email, string username)
        {
            await using var db = CreateAppDbContext();
            var user = new ApplicationUser {
                Email = email, NormalizedEmail = email.ToUpperInvariant(),
                UserName = username, NormalizedUserName = username.ToUpperInvariant(),
                SecurityStamp = Guid.NewGuid().ToString(), LockoutEnabled = true
            };
            user.PasswordHash = new PasswordHasher<ApplicationUser>().HashPassword(user, Password);
            db.Users.Add(user);
            var role = await db.Roles.SingleAsync(x => x.Name == "User");
            db.UserRoles.Add(new IdentityUserRole<string> { UserId = user.Id, RoleId = role.Id });
            await db.SaveChangesAsync();
        }
        protected static async Task<AuthResponse> LoginAsync(HttpClient client, string identifier, string password)
        {
            return await PostJsonAsync<AuthResponse>(
                client,
                "/api/auth/login",
                new LoginRequest(identifier, password));
        }

        protected static async Task<T> PostJsonAsync<T>(HttpClient client, string requestUri, object payload)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            };
            request.Headers.Add("Origin", "http://localhost:5173");

            var response = await client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();

            response.StatusCode.Should().Be(HttpStatusCode.OK, $"response body: {body}");

            var value = await response.Content.ReadFromJsonAsync<T>(JsonOptions);
            value.Should().NotBeNull();

            return value!;
        }

        protected static async Task<T> GetJsonAsync<T>(HttpClient client, string requestUri)
        {
            var value = await client.GetFromJsonAsync<T>(requestUri, JsonOptions);
            value.Should().NotBeNull();

            return value!;
        }

        protected static void Authenticate(HttpClient client, string token)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        protected sealed record TestUser(string UserId, string Email, string Username, string Token);
    }
}
