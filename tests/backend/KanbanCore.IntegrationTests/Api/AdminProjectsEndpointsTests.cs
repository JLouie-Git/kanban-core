using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Features.Admin.Projects.GetStatistics;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Projects.GetDetails;
using KanbanCore.IntegrationTests.Fixtures;
using KanbanCore.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class AdminProjectsEndpointsTests : ApiEndpointTestBase
    {
        private const string ProjectStatisticsEndpoint = "/api/admin/projects/statistics";

        public AdminProjectsEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task GetStatistics_ShouldReturnZeroCountsForAnEmptyPlatform()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);
            var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
            Authenticate(client, admin.Token);

            using var response = await client.GetAsync(ProjectStatisticsEndpoint);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Headers.CacheControl.Should().NotBeNull();
            response.Headers.CacheControl!.NoStore.Should().BeTrue();
            var statistics = await response.Content.ReadFromJsonAsync<JsonElement>();
            statistics.GetProperty("totalProjects").GetInt64().Should().Be(0);
            statistics.GetProperty("activeProjects").GetInt64().Should().Be(0);
            statistics.GetProperty("inactiveProjects").GetInt64().Should().Be(0);
        }

        [Fact]
        public async Task GetStatistics_ShouldCountAllOwnersAndReflectDeactivationAndReactivation()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);
            using var adminClient = CreateClient(factory);

            var firstOwner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, firstOwner.Token);
            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient, "/api/projects", new CreateProjectRequest("First owner's project", "Description"));
            var details = await GetJsonAsync<GetProjectDetailsResponse>(ownerClient, $"/api/projects/{project.Id}");

            var secondOwner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, secondOwner.Token);
            await PostJsonAsync<CreateProjectResponse>(
                ownerClient, "/api/projects", new CreateProjectRequest("Second owner's project", "Description"));

            var admin = await LoginAsync(adminClient, "Administrator", "Admin:12345!");
            Authenticate(adminClient, admin.Token);
            (await GetJsonAsync<ProjectStatisticsDto>(adminClient, ProjectStatisticsEndpoint))
                .Should().Be(new ProjectStatisticsDto(2, 2, 0));

            Authenticate(ownerClient, firstOwner.Token);
            using var deactivate = await ownerClient.DeleteAsync($"/api/projects/{project.Id}?version={details.Version}");
            deactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await GetJsonAsync<ProjectStatisticsDto>(adminClient, ProjectStatisticsEndpoint))
                .Should().Be(new ProjectStatisticsDto(2, 1, 1));

            using var reactivate = await adminClient.PatchAsync($"/api/admin/projects/{project.Id}/reactivate", null);
            reactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await GetJsonAsync<ProjectStatisticsDto>(adminClient, ProjectStatisticsEndpoint))
                .Should().Be(new ProjectStatisticsDto(2, 2, 0));
        }

        [Fact]
        public async Task GetStatistics_ShouldRequireAnAuthenticatedActiveAdministrator()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            using var anonymous = await client.GetAsync(ProjectStatisticsEndpoint);
            anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            var user = await RegisterAsync(client);
            Authenticate(client, user.Token);
            using var nonAdmin = await client.GetAsync(ProjectStatisticsEndpoint);
            nonAdmin.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
            Authenticate(client, admin.Token);

            await using var db = CreateAppDbContext();
            var account = await db.Users.SingleAsync(account => account.UserName == "Administrator");
            account.Deactivate();
            await db.SaveChangesAsync();

            using var inactiveAdmin = await client.GetAsync(ProjectStatisticsEndpoint);
            inactiveAdmin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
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

        [Fact]
        public async Task AdminReactivation_RecordsOneActivityWithAdminActor_AndRepeatedRequestsDoNotDuplicateIt()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);
            var owner = await RegisterAsync(client);
            Authenticate(client, owner.Token);
            var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects",
                new CreateProjectRequest("Recovery project", "Description"));
            var details = await client.GetFromJsonAsync<GetProjectDetailsResponse>($"/api/projects/{project.Id}");
            var deactivate = await client.DeleteAsync($"/api/projects/{project.Id}?version={details!.Version}");
            deactivate.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);

            var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
            Authenticate(client, admin.Token);
            var adminId = GetUserId(admin.Token);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var reactivate = await client.PatchAsync($"/api/admin/projects/{project.Id}/reactivate", null);
                reactivate.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);
            }

            await using var observer = CreateKanbanDbContext();
            var activities = await observer.Activities.Where(activity => activity.ProjectId == project.Id).ToListAsync();
            activities.Should().HaveCount(3);
            activities.Should().ContainSingle(activity => activity.EventType == ActivityEventType.ProjectCreated);
            activities.Should().ContainSingle(activity => activity.EventType == ActivityEventType.ProjectDeactivated);
            var activation = activities.Single(activity => activity.EventType == ActivityEventType.ProjectActivated);
            activation.ActorUserId.Should().Be(adminId);
            activation.Project!.Name.Should().Be("Recovery project");
            var change = activation.FieldChanges.Should().ContainSingle().Subject;
            change.FieldName.Should().Be("IsActive");
            change.OldValue.Should().Be(bool.FalseString);
            change.NewValue.Should().Be(bool.TrueString);
            (await observer.Projects.SingleAsync(item => item.Id == project.Id)).IsActive.Should().BeTrue();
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
