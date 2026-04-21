using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class AdminProjectsEndpointsTests : ApiEndpointTestBase
    {
        public AdminProjectsEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task AdminProjectEndpoints_ShouldListProjectsAndMembersThroughHttp()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            var owner = await RegisterAsync(client);
            Authenticate(client, owner.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                client,
                "/api/projects",
                new CreateProjectRequest("Admin Visible Project", "Project visible to admin endpoints"));

            var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
            Authenticate(client, admin.Token);

            var projects = await client.GetFromJsonAsync<PagedResponse<ProjectDetailsDto>>("/admin/projects?page=1&pageSize=20");
            projects.Should().NotBeNull();
            projects!.Items.Should().Contain(x => x.ProjectId == project.Id && x.OwnerId == owner.UserId);

            var members = await client.GetFromJsonAsync<PagedResponse<ProjectMemberDto>>(
                $"/admin/projects/{project.Id}/members?page=1&pageSize=20");

            members.Should().NotBeNull();
        }
    }
}
