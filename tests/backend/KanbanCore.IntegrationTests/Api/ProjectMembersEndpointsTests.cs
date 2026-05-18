using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.ProjectMembers.AddMembers;
using KanbanCore.Application.Features.ProjectMembers.AddMembersBulk;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class ProjectMembersEndpointsTests : ApiEndpointTestBase
    {
        public ProjectMembersEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task ProjectMemberEndpoints_ShouldSupportAddListRemoveReactivateBulkAndAvailableUsers()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            var owner = await RegisterAsync(client);
            var member = await RegisterAsync(client);
            var candidate = await RegisterAsync(client);
            Authenticate(client, owner.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                client,
                "/api/projects",
                new CreateProjectRequest("Team Project", "Project member endpoint test"));

            var available = await client.GetFromJsonAsync<PagedResponse<AvailableUserDto>>(
                $"/api/projects/{project.Id}/members/available-users?search={candidate.Username}&page=1&pageSize=20");

            available.Should().NotBeNull();
            available!.Items.Should().Contain(x => x.UserId == candidate.UserId);

            var add = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(member.UserId));

            add.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var members = await client.GetFromJsonAsync<PagedResponse<ProjectMemberDto>>(
                $"/api/projects/{project.Id}/members?page=1&pageSize=20");

            members.Should().NotBeNull();
            members!.Items.Should().Contain(x => x.UserId == member.UserId && x.ProjectRole == "Member" && x.LeftAt == null && x.IsActive);

            var remove = await client.DeleteAsync($"/api/projects/{project.Id}/members/{member.UserId}");
            remove.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var reactivate = await client.PatchAsync($"/api/projects/{project.Id}/members/{member.UserId}/reactivate", null);
            reactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var bulk = await PostJsonAsync<AddProjectMembersResponse>(
                client,
                $"/api/projects/{project.Id}/members/bulk",
                new AddProjectMembersRequest(new[] { candidate.UserId, member.UserId }));

            bulk.Results.Should().Contain(x => x.UserId == candidate.UserId);
            bulk.Results.Should().Contain(x => x.UserId == member.UserId);
        }
    }
}
