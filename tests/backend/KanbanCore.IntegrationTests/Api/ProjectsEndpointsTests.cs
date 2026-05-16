using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Projects.GetDetails;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Application.Features.Projects.Update;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class ProjectsEndpointsTests : ApiEndpointTestBase
    {
        public ProjectsEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task ProjectEndpoints_ShouldRequireAuthAndSupportCrudStateThroughHttp()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            var unauthorized = await client.GetAsync("/api/projects");
            unauthorized.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            var user = await RegisterAsync(client);
            Authenticate(client, user.Token);
            var baseDate = DateTime.UtcNow.Date;

            var project = await PostJsonAsync<CreateProjectResponse>(
                client,
                "/api/projects",
                new CreateProjectRequest(
                    "Core Project",
                    "Project from endpoint test",
                    baseDate,
                    baseDate.AddDays(7)));

            var projects = await client.GetFromJsonAsync<PagedResponse<GetMyProjectResponse>>("/api/projects?page=1&pageSize=5");
            projects.Should().NotBeNull();
            projects!.Items.Should().Contain(x => x.Id == project.Id && x.Name == "Core Project");
            projects.Page.Should().Be(1);
            projects.PageSize.Should().Be(5);
            projects.TotalCount.Should().Be(1);

            var details = await client.GetFromJsonAsync<GetProjectDetailsResponse>($"/api/projects/{project.Id}");
            details.Should().NotBeNull();
            details!.Name.Should().Be("Core Project");
            details.IsOwner.Should().BeTrue();
            details.StartDate.Should().Be(baseDate);
            details.EndDate.Should().Be(baseDate.AddDays(7));
            details.Owner.UserId.Should().Be(user.UserId);
            details.Owner.Email.Should().Be(user.Email);

            var update = await client.PutAsJsonAsync(
                $"/api/projects/{project.Id}",
                new UpdateProjectRequest(
                    "Updated Core Project",
                    "Updated description",
                    baseDate,
                    baseDate.AddDays(7),
                    details.Version));

            update.StatusCode.Should().Be(HttpStatusCode.NoContent);

            details = await client.GetFromJsonAsync<GetProjectDetailsResponse>($"/api/projects/{project.Id}");
            details.Should().NotBeNull();
            details!.Name.Should().Be("Updated Core Project");

            var badDeactivate = await client.DeleteAsync($"/api/projects/{project.Id}");
            badDeactivate.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var deactivate = await client.DeleteAsync($"/api/projects/{project.Id}?version={details.Version}");
            deactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);

            details = await client.GetFromJsonAsync<GetProjectDetailsResponse>($"/api/projects/{project.Id}");
            details.Should().NotBeNull();
            details!.IsActive.Should().BeFalse();

            var reactivate = await client.PostAsync($"/api/projects/{project.Id}/reactivate?version={details.Version}", null);
            reactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
    }
}
