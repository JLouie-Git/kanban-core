using FluentAssertions;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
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

        [Fact]
        public async Task Register_ShouldHonorForwardedSchemeAndHost_ForSameOriginDeployment()
        {
            await using var factory = new KanbanApiFactory(ConnectionString, environmentName: "Production");
            using var client = factory.CreateClient(new()
            {
                AllowAutoRedirect = false,
                BaseAddress = new Uri("http://internal-api")
            });
            var unique = Guid.NewGuid().ToString("N");
            using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/register")
            {
                Content = JsonContent.Create(new RegisterRequest(
                    $"proxy-{unique}@example.test",
                    $"proxy-{unique}"[..16],
                    Password))
            };
            request.Headers.Add("Origin", "https://kanban.example.test");
            request.Headers.Add("X-Forwarded-Proto", "https");
            request.Headers.Add("X-Forwarded-Host", "kanban.example.test");

            using var response = await client.SendAsync(request);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        [Fact]
        public void ForwardedHeaders_ShouldLoadConfiguredNonLoopbackProxiesAndNetworks()
        {
            var configuration = new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownProxies:0"] = "10.20.30.40",
                ["ForwardedHeaders:KnownNetworks:0"] = "172.16.0.0/12"
            };
            using var factory = new KanbanApiFactory(
                ConnectionString,
                environmentName: "Production",
                configuration);

            var options = factory.Services
                .GetRequiredService<IOptions<ForwardedHeadersOptions>>()
                .Value;

            options.KnownProxies.Should().Contain(IPAddress.Parse("10.20.30.40"));
            options.KnownIPNetworks.Should().Contain(System.Net.IPNetwork.Parse("172.16.0.0/12"));
        }
    }
}
