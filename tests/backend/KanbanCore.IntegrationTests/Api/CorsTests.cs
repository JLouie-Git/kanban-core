using System.Net;
using FluentAssertions;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class CorsTests : ApiEndpointTestBase
    {
        public CorsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task PreflightRequest_ShouldReturnCorsHeaders_ForConfiguredOrigin()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);
            using var request = new HttpRequestMessage(HttpMethod.Options, "/api/auth/login");

            request.Headers.Add("Origin", "http://localhost:5173");
            request.Headers.Add("Access-Control-Request-Method", "POST");
            request.Headers.Add("Access-Control-Request-Headers", "content-type, authorization");

            using var response = await client.SendAsync(request);

            response.StatusCode.Should().Be(HttpStatusCode.NoContent);
            response.Headers.GetValues("Access-Control-Allow-Origin")
                .Should().ContainSingle("http://localhost:5173");
            response.Headers.GetValues("Access-Control-Allow-Methods")
                .Should().Contain(value => value.Contains("POST"));
            response.Headers.GetValues("Access-Control-Allow-Headers")
                .Should().Contain(value =>
                    value.Contains("content-type") &&
                    value.Contains("authorization"));
        }

        [Fact]
        public async Task PreflightRequest_ShouldNotFailStartup_WhenNoOriginsAreConfigured()
        {
            await using var factory = new KanbanApiFactory(ConnectionString, environmentName: "Production");
            using var client = CreateClient(factory);
            using var request = new HttpRequestMessage(HttpMethod.Options, "/api/auth/login");

            request.Headers.Add("Origin", "https://example.test");
            request.Headers.Add("Access-Control-Request-Method", "POST");

            using var response = await client.SendAsync(request);

            response.StatusCode.Should().NotBe(HttpStatusCode.InternalServerError);
            response.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
        }
    }
}
