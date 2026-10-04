using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Security.Claims;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Projects.GetDetails;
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

            var projects = await client.GetFromJsonAsync<PagedResponse<ProjectDetailsDto>>("/api/admin/projects?page=1&pageSize=20");
            projects.Should().NotBeNull();
            projects!.Items.Should().Contain(x => x.ProjectId == project.Id && x.OwnerId == owner.UserId);

            var members = await client.GetFromJsonAsync<PagedResponse<ProjectMemberDto>>(
                $"/api/admin/projects/{project.Id}/members?page=1&pageSize=20");

            members.Should().NotBeNull();
        }

        [Fact]
        public async Task AdminUsers_ShouldCreateOwnAndAppearAsOwnershipCandidatesWithoutBypassingProjectScope()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);
            using var adminClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var userOwnedProject = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("User Owned Project", "Project initially owned by a regular user"));

            var admin = await LoginAsync(adminClient, "Administrator", "Admin:12345!");
            var adminUserId = GetUserId(admin.Token);
            Authenticate(adminClient, admin.Token);

            var candidates = await ownerClient.GetFromJsonAsync<PagedResponse<AvailableUserDto>>(
                $"/api/projects/{userOwnedProject.Id}/members/available-users?page=1&pageSize=20");
            candidates.Should().NotBeNull();
            candidates!.Items.Should().Contain(x => x.Id == adminUserId);

            var adminOwnedProject = await PostJsonAsync<CreateProjectResponse>(
                adminClient,
                "/api/projects",
                new CreateProjectRequest("Admin Owned Project", "Admin-created project"));

            var adminProjectDetails = await adminClient.GetFromJsonAsync<GetProjectDetailsResponse>(
                $"/api/projects/{adminOwnedProject.Id}");
            adminProjectDetails.Should().NotBeNull();
            adminProjectDetails!.Owner.UserId.Should().Be(adminUserId);
            adminProjectDetails.IsOwner.Should().BeTrue();

            var unrelatedProjectResponse = await adminClient.GetAsync($"/api/projects/{userOwnedProject.Id}");
            unrelatedProjectResponse.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);

            var addAdminMember = await ownerClient.PostAsJsonAsync(
                $"/api/projects/{userOwnedProject.Id}/members",
                new AddProjectMemberRequest(adminUserId));
            addAdminMember.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);

            var transfer = await adminClient.PatchAsync(
                $"/api/admin/projects/{userOwnedProject.Id}/{adminUserId}/ownership",
                null);
            transfer.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);

            var transferredProjectDetails = await adminClient.GetFromJsonAsync<GetProjectDetailsResponse>(
                $"/api/projects/{userOwnedProject.Id}");
            transferredProjectDetails.Should().NotBeNull();
            transferredProjectDetails!.Owner.UserId.Should().Be(adminUserId);
            transferredProjectDetails.IsOwner.Should().BeTrue();
        }

        private static string GetUserId(string token)
        {
            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
            var userId = jwt.Claims.FirstOrDefault(x => x.Type == ClaimTypes.NameIdentifier)?.Value
                ?? jwt.Claims.FirstOrDefault(x => x.Type == JwtRegisteredClaimNames.Sub)?.Value;

            userId.Should().NotBeNullOrWhiteSpace();

            return userId!;
        }
    }
}
