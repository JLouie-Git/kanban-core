using FluentAssertions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class AuthEndpointsTests : ApiEndpointTestBase
    {
        public AuthEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task AuthEndpoints_ShouldRegisterAndLoginThroughHttp()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            var unique = Guid.NewGuid().ToString("N");
            var email = $"user-{unique}@example.test";
            var username = $"user-{unique}"[..16];

            var register = await PostJsonAsync<AuthResponse>(
                client,
                "/auth/register",
                new RegisterRequest(email, username, Password));

            register.Token.Should().NotBeNullOrWhiteSpace();

            var login = await PostJsonAsync<AuthResponse>(
                client,
                "/auth/login",
                new LoginRequest(username, Password));

            login.Token.Should().NotBeNullOrWhiteSpace();
        }
    }
}
