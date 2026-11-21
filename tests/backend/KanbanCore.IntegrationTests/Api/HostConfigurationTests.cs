using System.Net;
using FluentAssertions;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class HostConfigurationTests : ApiEndpointTestBase
{
    public HostConfigurationTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    [InlineData("Preview")]
    public async Task NonProduction_ShouldServeRequests_WithoutHostOverride(string environment)
    {
        await using var factory = new KanbanApiFactory(ConnectionString, environmentName: environment);
        using var client = factory.CreateClient(new()
        {
            BaseAddress = new Uri("https://preview.example.test"),
            AllowAutoRedirect = false
        });

        factory.Services.GetRequiredService<IConfiguration>()["AllowedHosts"].Should().Be("*");
        using var response = await client.GetAsync("/api/projects");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.Contains("Strict-Transport-Security").Should().BeFalse();
    }

    [Fact]
    public void Production_ShouldRejectSharedWildcardDefault()
    {
        using var factory = new KanbanApiFactory(ConnectionString, environmentName: "Production",
            configurationOverrides: new Dictionary<string, string?> { ["AllowedHosts"] = "*" });

        Action start = () => { using var client = factory.CreateClient(); };
        start.Should().Throw<OptionsValidationException>();
    }
}
