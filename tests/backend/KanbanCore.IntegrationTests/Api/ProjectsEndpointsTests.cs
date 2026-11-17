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
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc;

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
        public async Task GetProjects_ShouldFilterCurrentOwnershipAndActiveMembershipBeforePagination()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);
            var owner = await RegisterAsync(client);
            var other = await RegisterAsync(client);
            Authenticate(client, owner.Token);

            var active = new Project("Active", "Owned with active membership", owner.UserId);
            var inactive = new Project("Inactive", "Owned with active membership", owner.UserId);
            inactive.Deactivate();

            // Seed an inactive owner membership directly because the project workflow prevents owners from leaving.
            var inactiveMembership = new Project("Inactive membership", "Owned without active membership", owner.UserId);
            inactiveMembership.Members.Single().Leave();

            var shared = new Project("Shared", "Active membership without ownership", other.UserId);
            shared.AddMember(owner.UserId);
            var former = new Project("Former", "Former membership without ownership", other.UserId);
            former.AddMember(owner.UserId);
            former.RemoveMember(owner.UserId);

            await using (var db = CreateKanbanDbContext())
            {
                db.Projects.AddRange(active, inactive, inactiveMembership, shared, former);
                await db.SaveChangesAsync();
            }

            var unfiltered = await GetJsonAsync<PagedResponse<GetMyProjectResponse>>(client, "/api/projects");
            unfiltered.Items.Select(project => project.Id).Should()
                .BeEquivalentTo(new[] { active.Id, inactive.Id, inactiveMembership.Id, shared.Id, former.Id });
            unfiltered.TotalCount.Should().Be(5);

            var explicitlyUnfiltered = await GetJsonAsync<PagedResponse<GetMyProjectResponse>>(
                client, "/api/projects?ownedByMe=false");
            explicitlyUnfiltered.Should().BeEquivalentTo(unfiltered, options => options.WithStrictOrdering());

            var firstPage = await GetJsonAsync<PagedResponse<GetMyProjectResponse>>(
                client, $"/api/projects?ownedByMe=true&ownerId={other.UserId}&page=1&pageSize=1");
            firstPage.Items.Should().ContainSingle(project => project.Id == active.Id && project.IsActive);
            firstPage.Page.Should().Be(1);
            firstPage.PageSize.Should().Be(1);
            firstPage.TotalCount.Should().Be(2);
            firstPage.TotalPages.Should().Be(2);

            var secondPage = await GetJsonAsync<PagedResponse<GetMyProjectResponse>>(
                client, "/api/projects?ownedByMe=true&page=2&pageSize=1");
            secondPage.Items.Should().ContainSingle(project => project.Id == inactive.Id && !project.IsActive);
            secondPage.Page.Should().Be(2);
            secondPage.TotalCount.Should().Be(2);
            secondPage.TotalPages.Should().Be(2);

            var beyondLastPage = await GetJsonAsync<PagedResponse<GetMyProjectResponse>>(
                client, "/api/projects?ownedByMe=true&page=3&pageSize=1");
            beyondLastPage.Items.Should().BeEmpty();
            beyondLastPage.Page.Should().Be(3);
            beyondLastPage.TotalCount.Should().Be(2);
            beyondLastPage.TotalPages.Should().Be(2);
        }

        [Theory]
        [InlineData("")]
        [InlineData("1")]
        [InlineData("00000000-0000-0000-0000-000000000001")]
        public async Task GetProjects_ShouldReturnValidationProblemForInvalidOwnerFilter(string value)
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);
            var user = await RegisterAsync(client);
            Authenticate(client, user.Token);

            using var response = await client.GetAsync($"/api/projects?ownedByMe={value}");

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
            var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(JsonOptions);
            problem!.Errors.Should().ContainKey("ownedByMe");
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
            const string ownedProjectsEndpoint = "/api/projects?ownedByMe=true";
            var ownedBeforeTransfer = await GetJsonAsync<PagedResponse<GetMyProjectResponse>>(client, ownedProjectsEndpoint);
            ownedBeforeTransfer.Items.Should().ContainSingle(item => item.Id == project.Id);

            var transfer = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/transfer-owner",
                new TransferProjectOwnerRequest(newOwner.UserId));
            transfer.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var previousOwnerDetails = await client.GetFromJsonAsync<GetProjectDetailsResponse>($"/api/projects/{project.Id}");
            previousOwnerDetails.Should().NotBeNull();
            previousOwnerDetails!.IsOwner.Should().BeFalse();
            previousOwnerDetails.Owner.UserId.Should().Be(newOwner.UserId);

            var ownedAfterTransfer = await GetJsonAsync<PagedResponse<GetMyProjectResponse>>(client, ownedProjectsEndpoint);
            ownedAfterTransfer.Items.Should().BeEmpty();
            ownedAfterTransfer.TotalCount.Should().Be(0);
            ownedAfterTransfer.TotalPages.Should().Be(0);

            var unfilteredAfterTransfer = await GetJsonAsync<PagedResponse<GetMyProjectResponse>>(client, "/api/projects");
            unfilteredAfterTransfer.Items.Should().ContainSingle(item => item.Id == project.Id);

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
            var newOwnerProjects = await GetJsonAsync<PagedResponse<GetMyProjectResponse>>(client, ownedProjectsEndpoint);
            newOwnerProjects.Items.Should().ContainSingle(item => item.Id == project.Id);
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
