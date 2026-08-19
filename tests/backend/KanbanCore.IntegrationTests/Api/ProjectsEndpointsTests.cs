using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Projects.GetDetails;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Application.Features.Projects.Transfer;
using KanbanCore.Application.Features.Projects.Update;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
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

        [Fact]
        public async Task TransferOwnerEndpoint_ShouldAllowOwnerAndUpdateOwnerPermissions()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            var owner = await RegisterAsync(client);
            var newOwner = await RegisterAsync(client);
            var outsider = await RegisterAsync(client);
            Authenticate(client, owner.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                client,
                "/api/projects",
                new CreateProjectRequest("Transfer Project", "Ownership transfer endpoint test"));

            var addMember = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(newOwner.UserId));
            addMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            Authenticate(client, outsider.Token);
            var forbiddenTransfer = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/transfer-owner",
                new TransferProjectOwnerRequest(newOwner.UserId));
            forbiddenTransfer.StatusCode.Should().Be(HttpStatusCode.NotFound);

            Authenticate(client, owner.Token);
            var transfer = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/transfer-owner",
                new TransferProjectOwnerRequest(newOwner.UserId));
            transfer.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var previousOwnerDetails = await client.GetFromJsonAsync<GetProjectDetailsResponse>($"/api/projects/{project.Id}");
            previousOwnerDetails.Should().NotBeNull();
            previousOwnerDetails!.IsOwner.Should().BeFalse();
            previousOwnerDetails.Owner.UserId.Should().Be(newOwner.UserId);

            var previousOwnerUpdate = await client.PutAsJsonAsync(
                $"/api/projects/{project.Id}",
                new UpdateProjectRequest(
                    "Previous Owner Update",
                    "Should not be allowed",
                    null,
                    null,
                    previousOwnerDetails.Version));
            previousOwnerUpdate.StatusCode.Should().Be(HttpStatusCode.NotFound);

            Authenticate(client, newOwner.Token);
            var newOwnerDetails = await client.GetFromJsonAsync<GetProjectDetailsResponse>($"/api/projects/{project.Id}");
            newOwnerDetails.Should().NotBeNull();
            newOwnerDetails!.IsOwner.Should().BeTrue();
            newOwnerDetails.Owner.UserId.Should().Be(newOwner.UserId);
        }

        [Fact]
        public async Task TransferOwnerEndpoint_ShouldAllowOwner_WhenProjectIsInactive()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            var owner = await RegisterAsync(client);
            var newOwner = await RegisterAsync(client);
            Authenticate(client, owner.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                client,
                "/api/projects",
                new CreateProjectRequest("Inactive Transfer Project", "Inactive ownership transfer endpoint test"));

            var addMember = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(newOwner.UserId));
            addMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var details = await client.GetFromJsonAsync<GetProjectDetailsResponse>($"/api/projects/{project.Id}");
            details.Should().NotBeNull();

            var deactivate = await client.DeleteAsync($"/api/projects/{project.Id}?version={details!.Version}");
            deactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var transfer = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/transfer-owner",
                new TransferProjectOwnerRequest(newOwner.UserId));
            transfer.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var previousOwnerDetails = await client.GetFromJsonAsync<GetProjectDetailsResponse>($"/api/projects/{project.Id}");
            previousOwnerDetails.Should().NotBeNull();
            previousOwnerDetails!.IsActive.Should().BeFalse();
            previousOwnerDetails.IsOwner.Should().BeFalse();
            previousOwnerDetails.Owner.UserId.Should().Be(newOwner.UserId);

            Authenticate(client, newOwner.Token);
            var newOwnerDetails = await client.GetFromJsonAsync<GetProjectDetailsResponse>($"/api/projects/{project.Id}");
            newOwnerDetails.Should().NotBeNull();
            newOwnerDetails!.IsActive.Should().BeFalse();
            newOwnerDetails.IsOwner.Should().BeTrue();
            newOwnerDetails.Owner.UserId.Should().Be(newOwner.UserId);
        }
    }
}
