using System.Net;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Me.GetDashboardProjectLookup;
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class DashboardProjectLookupEndpointsTests : ApiEndpointTestBase
{
    private const string Endpoint = "/api/me/dashboard/projects/lookup";

    public DashboardProjectLookupEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task Lookup_ShouldRequireAuthentication()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(Endpoint);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Lookup_ShouldFilterByAccessAndNameBeforePagingAndOrderByNameThenId()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var requester = await RegisterAsync(client);
        var other = await RegisterAsync(client);
        Authenticate(client, requester.Token);

        var owned = new Project("Beta Release", "Owned project", requester.UserId);
        var shared = new Project("Beta Release", "Shared project", other.UserId);
        shared.AddMember(requester.UserId);
        var laterMatch = new Project("Gamma Release", "Later match", requester.UserId);

        var inactive = new Project("A Release", "Inactive owned project", requester.UserId);
        inactive.Deactivate();
        var former = new Project("B Release", "Former membership", other.UserId);
        former.AddMember(requester.UserId);
        former.RemoveMember(requester.UserId);
        var unrelated = new Project("C Release", "Unrelated project", other.UserId);
        var nonMatch = new Project("D Roadmap", "Release is only in the description", requester.UserId);

        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.AddRange(owned, shared, laterMatch, inactive, former, unrelated, nonMatch);
            await db.SaveChangesAsync();
        }

        var tiedProjects = new[] { owned, shared }.OrderBy(project => project.Id).ToArray();
        var lookup = $"{Endpoint}?search=%20rElEaSe%20&pageSize=1&userId={other.UserId}";
        var first = await GetJsonAsync<PagedResponse<JsonElement>>(client, lookup);
        var firstItem = first.Items.Should().ContainSingle().Which;
        firstItem.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo("projectId", "name");
        firstItem.Deserialize<DashboardProjectLookupDto>(JsonOptions).Should().Be(
            new DashboardProjectLookupDto(tiedProjects[0].Id, tiedProjects[0].Name));
        first.Page.Should().Be(1);
        first.PageSize.Should().Be(1);
        first.TotalCount.Should().Be(3);
        first.TotalPages.Should().Be(3);

        var second = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(client, $"{lookup}&page=2");
        second.Items.Should().ContainSingle().Which.Should().Be(
            new DashboardProjectLookupDto(tiedProjects[1].Id, tiedProjects[1].Name));
        var third = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(client, $"{lookup}&page=3");
        third.Items.Should().ContainSingle().Which.Should().Be(
            new DashboardProjectLookupDto(laterMatch.Id, laterMatch.Name));
    }

    [Fact]
    public async Task Lookup_ShouldUseDefaultPaginationForBlankSearchAndReturnEmptyPages()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        Authenticate(client, owner.Token);

        var project = new Project(@"Plan 50%_\", "Project with search metacharacters", owner.UserId);
        var other = new Project("Plan 50xy", "Wildcard decoy", owner.UserId);
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.AddRange(project, other);
            await db.SaveChangesAsync();
        }

        var defaultPage = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(client, Endpoint);
        defaultPage.Page.Should().Be(1);
        defaultPage.PageSize.Should().Be(20);
        defaultPage.TotalCount.Should().Be(2);
        defaultPage.TotalPages.Should().Be(1);
        defaultPage.Items.Should().HaveCount(2);

        foreach (var search in new[] { "", "%20%20" })
        {
            var blank = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(client, $"{Endpoint}?search={search}");
            blank.Should().BeEquivalentTo(defaultPage);
        }

        var literal = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(client, $"{Endpoint}?search=50%25_");
        literal.Items.Should().ContainSingle().Which.ProjectId.Should().Be(project.Id);
        var backslash = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(client, $"{Endpoint}?search=%5C");
        backslash.Items.Should().ContainSingle().Which.ProjectId.Should().Be(project.Id);

        var noMatches = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(client, $"{Endpoint}?search=missing");
        noMatches.Should().BeEquivalentTo(new PagedResponse<DashboardProjectLookupDto>([], 1, 20, 0, 0));

        var pastLastPage = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(
            client, $"{Endpoint}?page={int.MaxValue}");
        pastLastPage.Should().BeEquivalentTo(new PagedResponse<DashboardProjectLookupDto>([], int.MaxValue, 20, 2, 1));
    }

    [Fact]
    public async Task Lookup_ShouldRejectSearchContainingANullCharacter()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var requester = await RegisterAsync(client);
        Authenticate(client, requester.Token);

        using var response = await client.GetAsync($"{Endpoint}?search=owned%00project");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    public async Task Lookup_ShouldRejectInvalidPagination(string query)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var requester = await RegisterAsync(client);
        Authenticate(client, requester.Token);

        using var response = await client.GetAsync($"{Endpoint}?{query}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
