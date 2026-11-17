using System.Net;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class SwaggerEndpointsTests : ApiEndpointTestBase
{
    public SwaggerEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task SwaggerDocument_ShouldDescribeLoginRequest_AndBearerAuthentication()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/swagger/v1/swagger.json");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        root.GetProperty("openapi").GetString().Should().StartWith("3.");
        root.GetProperty("paths").EnumerateObject().Should().OnlyContain(path => path.Name.StartsWith("/api/"));
        root.GetProperty("paths").GetProperty("/api/auth/login").GetProperty("post")
            .GetProperty("requestBody").GetProperty("content")
            .TryGetProperty("application/json", out _).Should().BeTrue();
        root.GetProperty("components").GetProperty("securitySchemes")
            .GetProperty("Bearer").GetProperty("scheme").GetString().Should().Be("bearer");
    }

    [Theory]
    [InlineData("/api/admin/projects/creation-history", "range")]
    [InlineData("/api/admin/users/registration-history", "range")]
    [InlineData("/api/me/dashboard/tasks", "outcome")]
    [InlineData("/api/me/dashboard/tasks/completion-history", "range")]
    public async Task SwaggerDocument_ShouldUseDocumentedDashboardQueryParameterNames(string path, string parameterName)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);

        var swagger = await GetJsonAsync<JsonElement>(client, "/swagger/v1/swagger.json");
        var parameters = swagger.GetProperty("paths").GetProperty(path).GetProperty("get").GetProperty("parameters");
        var parameter = parameters.EnumerateArray().Should().ContainSingle().Which;
        parameter.GetProperty("name").GetString().Should().Be(parameterName);
        parameter.GetProperty("in").GetString().Should().Be("query");
    }
}
