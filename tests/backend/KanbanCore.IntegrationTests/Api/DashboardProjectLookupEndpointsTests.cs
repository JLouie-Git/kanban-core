using System.Net;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Me.GetDashboardProjectLookup;
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class DashboardProjectLookupEndpointsTests : ApiEndpointTestBase
{
    private const string Endpoint = "/api/me/dashboard/projects/lookup";

    public DashboardProjectLookupEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task Lookup_ShouldSelectTheNewestEligibleProjectsBeforePagingWhenRecentFirstIsRequested()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var requester = await RegisterAsync(client);
        var other = await RegisterAsync(client);
        Authenticate(client, requester.Token);

        var older = new Project("Alpha Release", "Older owned project", requester.UserId);
        var owned = new Project("Zeta Release", "Recently updated owned project", requester.UserId);
        var shared = new Project("Beta Release", "Recently updated shared project", other.UserId);
        shared.AddMember(requester.UserId);
        var inactive = new Project("Inactive Release", "Newer but inactive", requester.UserId);
        inactive.Deactivate();
        var privateProject = new Project("Private Release", "Newer but inaccessible", other.UserId);
        var nonMatch = new Project("Roadmap", "Newer but does not match the search", requester.UserId);
        var formerProjects = Enumerable.Range(1, 25).Select(index => {
            var project = new Project($"Former Release {index}", "Newer but no active membership", other.UserId);
            project.AddMember(requester.UserId);
            project.RemoveMember(requester.UserId);
            return project;
        }).ToArray();
        var latestTime = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.AddRange(older, owned, shared, inactive, privateProject, nonMatch);
            db.Projects.AddRange(formerProjects);
            foreach (var project in new[] { inactive, privateProject, nonMatch }.Concat(formerProjects))
                db.Entry(project).Property(item => item.UpdatedAt).CurrentValue = latestTime;
            db.Entry(owned).Property(item => item.UpdatedAt).CurrentValue = latestTime.AddDays(-1);
            db.Entry(shared).Property(item => item.UpdatedAt).CurrentValue = latestTime.AddDays(-1);
            db.Entry(older).Property(item => item.UpdatedAt).CurrentValue = latestTime.AddDays(-2);
            await db.SaveChangesAsync();
        }

        var tiedProjects = new[] { owned, shared }.OrderBy(project => project.Id).ToArray();
        var query = $"{Endpoint}?recentFirst=true&search=Release&pageSize=1&userId={other.UserId}";
        for (var page = 1; page <= 3; page++)
        {
            var result = await GetJsonAsync<PagedResponse<JsonElement>>(client, $"{query}&page={page}");
            result.TotalCount.Should().Be(3);
            result.TotalPages.Should().Be(3);
            result.PageSize.Should().Be(1);
            var item = result.Items.Should().ContainSingle().Which;
            item.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo("projectId", "name");
            item.GetProperty("projectId").GetGuid().Should().Be(page <= 2 ? tiedProjects[page - 1].Id : older.Id);
        }

        var defaultSelection = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(
            client, $"{Endpoint}?recentFirst=true&pageSize=1");
        defaultSelection.TotalCount.Should().Be(4);
        defaultSelection.Items.Should().ContainSingle().Which.ProjectId.Should().Be(nonMatch.Id);

        var defaultOrder = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(client, $"{Endpoint}?search=Release");
        var explicitNameOrder = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(
            client, $"{Endpoint}?search=Release&recentFirst=false");
        explicitNameOrder.Should().BeEquivalentTo(defaultOrder);
        defaultOrder.Items.First().ProjectId.Should().Be(older.Id);

        var empty = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(
            client, $"{Endpoint}?recentFirst=true&search=missing");
        empty.Items.Should().BeEmpty();
        empty.TotalCount.Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?recentFirst=")]
    [InlineData("?recentFirst=false")]
    public async Task Lookup_ShouldUseNameOrderWhenRecentFirstIsNullOrFalse(string query)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var requester = await RegisterAsync(client);
        Authenticate(client, requester.Token);

        var olderAlpha = new Project("Alpha", "Alphabetically first but older", requester.UserId);
        var newerZeta = new Project("Zeta", "Recently updated but alphabetically last", requester.UserId);
        var updatedAt = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.AddRange(olderAlpha, newerZeta);
            db.Entry(olderAlpha).Property(project => project.UpdatedAt).CurrentValue = updatedAt.AddDays(-1);
            db.Entry(newerZeta).Property(project => project.UpdatedAt).CurrentValue = updatedAt;
            await db.SaveChangesAsync();
        }

        var result = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(client, Endpoint + query);
        result.Items.Select(project => project.ProjectId).Should().Equal(olderAlpha.Id, newerZeta.Id);
    }

    [Theory]
    [InlineData("latest")]
    [InlineData("null")]
    public async Task Lookup_ShouldRejectAnInvalidRecentFirstValue(string value)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var requester = await RegisterAsync(client);
        Authenticate(client, requester.Token);

        using var response = await client.GetAsync($"{Endpoint}?recentFirst={value}");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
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
