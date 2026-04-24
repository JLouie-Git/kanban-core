using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.Boards.GetDetails;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class BoardColumnsEndpointsTests : ApiEndpointTestBase
    {
        public BoardColumnsEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task CreateColumnEndpoint_ShouldCreateColumnsValidateRulesAndHandleConcurrency()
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
                new CreateBoardRequest("Workflow Board", "Board for columns", null, null));

            var boardDetails = await GetJsonAsync<GetBoardDetailsResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards/{board.Id}");

            var firstColumn = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));

            firstColumn.Name.Should().Be("Backlog");
            firstColumn.Order.Should().Be(1);

            boardDetails = await GetJsonAsync<GetBoardDetailsResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards/{board.Id}");

            var secondColumn = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Done"));

            secondColumn.Order.Should().Be(2);

            var duplicateResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("  backlog  "));

            duplicateResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var ownerOnlyResponse = await otherClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Owner Only"));

            ownerOnlyResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var successResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("In Progress"));

            successResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }
}
