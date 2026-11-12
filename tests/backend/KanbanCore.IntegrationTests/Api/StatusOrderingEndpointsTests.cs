using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Statuses.GetList;
using KanbanCore.Application.Features.Statuses.Reorder;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class StatusOrderingEndpointsTests : ApiEndpointTestBase
{
    public StatusOrderingEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task Ordering_PersistsMoves_AppendsCreates_AndRejectsStaleOrUnauthorizedRequests()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        using var anonymous = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var member = await RegisterAsync(anonymous);
        Authenticate(client, owner.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Project", "Status order"));
        var board = await PostJsonAsync<CreateBoardResponse>(client, $"/api/projects/{project.Id}/boards", new CreateBoardRequest("Board", null, null, null));
        var url = $"/api/boards/{board.Id}/statuses";
        var first = await PostJsonAsync<CreateStatusResponse>(client, url, new CreateStatusRequest("Zebra"));
        var second = await PostJsonAsync<CreateStatusResponse>(client, url, new CreateStatusRequest("Alpha"));
        var third = await PostJsonAsync<CreateStatusResponse>(client, url, new CreateStatusRequest("Middle"));
        var endpoint = $"{url}/{third.Id}/order";
        var move = new ReorderStatusRequest(1, third.Version);

        (await anonymous.PatchAsJsonAsync(endpoint, move)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Authenticate(anonymous, member.Token);
        (await client.PostAsJsonAsync($"/api/projects/{project.Id}/members", new AddProjectMemberRequest(member.UserId))).EnsureSuccessStatusCode();
        (await anonymous.PatchAsJsonAsync(endpoint, move)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PatchAsJsonAsync(endpoint, new ReorderStatusRequest(0, third.Version))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PatchAsJsonAsync(endpoint, move)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var ordered = await GetJsonAsync<List<GetStatusListItemResponse>>(client, url);
        ordered.Select(status => status.Id).Should().Equal(third.Id, first.Id, second.Id);
        ordered.Select(status => status.Order).Should().Equal(1, 2, 3);
        (await client.PatchAsJsonAsync(endpoint, move)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var appended = await PostJsonAsync<CreateStatusResponse>(client, url, new CreateStatusRequest("A new status"));
        appended.Order.Should().Be(4);
        (await client.PatchAsJsonAsync(endpoint, new ReorderStatusRequest(99, ordered[0].Version))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetJsonAsync<List<GetStatusListItemResponse>>(client, url)).Select(status => status.Id)
            .Should().Equal(first.Id, second.Id, appended.Id, third.Id);

        var latest = (await GetJsonAsync<List<GetStatusListItemResponse>>(client, url)).Single(status => status.Id == third.Id);
        var concurrent = await Task.WhenAll(
            client.PatchAsJsonAsync(endpoint, new ReorderStatusRequest(1, latest.Version)),
            client.PatchAsJsonAsync(endpoint, new ReorderStatusRequest(2, latest.Version)));
        concurrent.Select(response => response.StatusCode).Should().BeEquivalentTo(
            new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict });
        foreach (var response in concurrent) response.Dispose();
        (await GetJsonAsync<List<GetStatusListItemResponse>>(client, url)).Select(status => status.Order)
            .Should().Equal(1, 2, 3, 4);
    }
}
