using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api
{
    public abstract class ApiEndpointTestBase : IntegrationTestBase
    {
        protected const string Password = "Password:12345!";
        protected const string ChangedPassword = "Password:67890!";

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

            var auth = await PostJsonAsync<AuthResponse>(
                client,
                "/auth/register",
                new RegisterRequest(email, username, Password));

            await using var db = CreateAppDbContext();
            var userId = await db.Users
                .Where(x => x.Email == email)
                .Select(x => x.Id)
                .SingleAsync();

            return new TestUser(userId, email, username, auth.Token);
        }

        protected static async Task<AuthResponse> LoginAsync(HttpClient client, string identifier, string password)
        {
            return await PostJsonAsync<AuthResponse>(
                client,
                "/auth/login",
                new LoginRequest(identifier, password));
        }

        protected static async Task<T> PostJsonAsync<T>(HttpClient client, string requestUri, object payload)
        {
            var response = await client.PostAsJsonAsync(requestUri, payload);

            response.StatusCode.Should().Be(HttpStatusCode.OK);

            var value = await response.Content.ReadFromJsonAsync<T>();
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
