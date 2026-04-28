using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class BoardStatusesEndpointsTests : ApiEndpointTestBase
    {
        public BoardStatusesEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task CreateStatusEndpoint_ShouldCreateStatusValidateRulesAndPersist()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);
            using var otherClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var otherUser = await RegisterAsync(otherClient);
            Authenticate(otherClient, otherUser.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for statuses", null, null));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("  Open  "));

            open.BoardId.Should().Be(board.Id);
            open.Name.Should().Be("Open");

            var duplicateResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("open"));

            duplicateResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var missingNameResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("   "));

            missingNameResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var tooLongNameResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest(new string('A', 26)));

            tooLongNameResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var ownerOnlyResponse = await otherClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Owner Only"));

            ownerOnlyResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            await using var verifyDb = CreateKanbanDbContext();
            var persisted = await verifyDb.Statuses
                .AsNoTracking()
                .Where(status => status.BoardId == board.Id)
                .SingleAsync();

            persisted.Id.Should().Be(open.Id);
            persisted.Name.Should().Be("Open");
            persisted.NormalizedName.Should().Be("OPEN");
        }

        [Fact]
        public async Task CreateStatusEndpoint_ShouldEnforceNameUniqueness_ForConcurrentCreates()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for statuses", null, null));

            var createFirst = ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Review"));
            var createSecond = ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("review"));

            var responses = await Task.WhenAll(createFirst, createSecond);

            responses.Select(response => response.StatusCode)
                .Should()
                .BeEquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });

            await using var verifyDb = CreateKanbanDbContext();
            var persistedCount = await verifyDb.Statuses
                .AsNoTracking()
                .CountAsync(status => status.BoardId == board.Id);

            persistedCount.Should().Be(1);
        }
    }
}
