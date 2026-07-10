using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Boards.GetDetails;
using KanbanCore.Application.Features.Boards.GetDrawerDetails;
using KanbanCore.Application.Features.Boards.GetList;
using KanbanCore.Application.Features.Boards.GetProjectList;
using KanbanCore.Application.Features.Boards.GetWorkspaceSummary;
using KanbanCore.Application.Features.Boards.Update;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Domain.Enums;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class BoardsEndpointsTests : ApiEndpointTestBase
    {
        public BoardsEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task BoardEndpoints_ShouldSupportCreateUpdateDeactivateReactivateStatusAndSorting()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = factory.CreateClient(new()
            {
                AllowAutoRedirect = false,
                BaseAddress = new Uri("https://localhost")
            });

            var user = await RegisterAsync(client);
            Authenticate(client, user.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                client,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var firstBoard = await PostJsonAsync<CreateBoardResponse>(
                client,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest(
                    "Sprint Board",
                    "Initial work",
                    DateTime.UtcNow.Date.AddMonths(-1),
                    DateTime.UtcNow.Date.AddDays(1)));

            var secondBoard = await PostJsonAsync<CreateBoardResponse>(
                client,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest(
                    "Planning Board",
                    "Future work",
                    DateTime.UtcNow.Date.AddDays(2),
                    DateTime.UtcNow.Date.AddDays(5)));

            firstBoard.Name.Should().Be("Sprint Board");
            firstBoard.ProjectId.Should().Be(project.Id);

            var details = await GetJsonAsync<GetBoardDetailsResponse>(
                client,
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}");

            details.Should().NotBeNull();
            details!.Status.Should().Be(BoardStatus.Ongoing);
            details.IsActive.Should().BeTrue();

            var drawerDetails = await GetJsonAsync<GetBoardDrawerDetailsResponse>(
                client,
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}/drawer");

            drawerDetails.Should().NotBeNull();
            drawerDetails!.Name.Should().Be("Sprint Board");
            drawerDetails.Description.Should().Be("Initial work");
            drawerDetails.Status.Should().Be(BoardStatus.Ongoing);
            drawerDetails.Version.Should().Be(details.Version);

            var workspaceSummary = await GetJsonAsync<GetBoardWorkspaceSummaryResponse>(
                client,
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}/workspace-summary");

            workspaceSummary.Should().NotBeNull();
            workspaceSummary!.Name.Should().Be("Sprint Board");
            workspaceSummary.Status.Should().Be(BoardStatus.Ongoing);
            workspaceSummary.IsActive.Should().BeTrue();

            var updateResponse = await client.PatchAsJsonAsync(
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}",
                new UpdateBoardRequest(
                    "Updated Sprint Board",
                    "Updated work",
                    firstBoard.StartDate,
                    firstBoard.EndDate,
                    details.Version));

            updateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            details = await GetJsonAsync<GetBoardDetailsResponse>(
                client,
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}");

            details.Should().NotBeNull();
            details!.Name.Should().Be("Updated Sprint Board");
            details.Description.Should().Be("Updated work");

            var deactivateResponse = await client.DeleteAsync(
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}?version={details.Version}");

            deactivateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            details = await GetJsonAsync<GetBoardDetailsResponse>(
                client,
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}");

            details.Should().NotBeNull();
            details!.IsActive.Should().BeFalse();
            details.DeactivatedAt.Should().NotBeNull();

            var list = await GetJsonAsync<PagedResponse<GetBoardListItemResponse>>(
                client,
                $"/api/projects/{project.Id}/boards?page=1&pageSize=20");

            list.Should().NotBeNull();
            list!.Items.Select(x => x.Id).Should().ContainInOrder(secondBoard.Id, firstBoard.Id);
            list.Items.Single(x => x.Id == secondBoard.Id).Status.Should().Be(BoardStatus.Pending);
            list.Items.Single(x => x.Id == firstBoard.Id).IsActive.Should().BeFalse();

            var projectList = await GetJsonAsync<PagedResponse<GetProjectBoardListItemResponse>>(
                client,
                $"/api/projects/{project.Id}/boards/project-list?page=1&pageSize=20");

            projectList.Should().NotBeNull();
            projectList!.Items.Select(x => x.Id).Should().ContainInOrder(secondBoard.Id, firstBoard.Id);
            projectList.Items.Single(x => x.Id == secondBoard.Id).Status.Should().Be(BoardStatus.Pending);
            projectList.Items.Single(x => x.Id == firstBoard.Id).IsActive.Should().BeFalse();

            var reactivateResponse = await client.PatchAsync(
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}/reactivate?version={details.Version}",
                content: null);

            reactivateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            details = await GetJsonAsync<GetBoardDetailsResponse>(
                client,
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}");

            details.Should().NotBeNull();
            details!.IsActive.Should().BeTrue();
            details.DeactivatedAt.Should().BeNull();
        }
    }
}
