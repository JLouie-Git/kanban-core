using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Boards.GetDetails;
using KanbanCore.Application.Features.Boards.GetList;
using KanbanCore.Application.Features.Boards.Update;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Domain.Enums;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api
{
    public sealed class BoardsEndpointsTests : IntegrationTestBase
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

            var token = await RegisterAndGetTokenAsync(client);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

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
                    DateTime.UtcNow.Date.AddDays(-1),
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

            var details = await client.GetFromJsonAsync<GetBoardDetailsResponse>(
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}");

            details.Should().NotBeNull();
            details!.Status.Should().Be(BoardStatus.Ongoing);
            details.IsActive.Should().BeTrue();

            var updateResponse = await client.PatchAsJsonAsync(
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}",
                new UpdateBoardRequest(
                    "Updated Sprint Board",
                    "Updated work",
                    firstBoard.StartDate,
                    firstBoard.EndDate,
                    details.Version));

            updateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            details = await client.GetFromJsonAsync<GetBoardDetailsResponse>(
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}");

            details.Should().NotBeNull();
            details!.Name.Should().Be("Updated Sprint Board");
            details.Description.Should().Be("Updated work");

            var deactivateResponse = await client.DeleteAsync(
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}?version={details.Version}");

            deactivateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            details = await client.GetFromJsonAsync<GetBoardDetailsResponse>(
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}");

            details.Should().NotBeNull();
            details!.IsActive.Should().BeFalse();
            details.DeactivatedAt.Should().NotBeNull();

            var list = await client.GetFromJsonAsync<PagedResponse<GetBoardListItemResponse>>(
                $"/api/projects/{project.Id}/boards?page=1&pageSize=20");

            list.Should().NotBeNull();
            list!.Items.Select(x => x.Id).Should().ContainInOrder(secondBoard.Id, firstBoard.Id);
            list.Items.Single(x => x.Id == secondBoard.Id).Status.Should().Be(BoardStatus.Pending);
            list.Items.Single(x => x.Id == firstBoard.Id).IsActive.Should().BeFalse();

            var reactivateResponse = await client.PatchAsync(
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}/reactivate?version={details.Version}",
                content: null);

            reactivateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            details = await client.GetFromJsonAsync<GetBoardDetailsResponse>(
                $"/api/projects/{project.Id}/boards/{firstBoard.Id}");

            details.Should().NotBeNull();
            details!.IsActive.Should().BeTrue();
            details.DeactivatedAt.Should().BeNull();
        }

        private static async Task<string> RegisterAndGetTokenAsync(HttpClient client)
        {
            var auth = await PostJsonAsync<AuthResponse>(
                client,
                "/auth/register",
                new RegisterRequest(
                    $"user-{Guid.NewGuid():N}@example.test",
                    $"user-{Guid.NewGuid():N}"[..16],
                    "Password:12345!"));

            return auth.Token;
        }

        private static async Task<T> PostJsonAsync<T>(HttpClient client, string requestUri, object payload)
        {
            var response = await client.PostAsJsonAsync(requestUri, payload);

            response.StatusCode.Should().Be(HttpStatusCode.OK);

            var value = await response.Content.ReadFromJsonAsync<T>();
            value.Should().NotBeNull();

            return value!;
        }
    }
}
