using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.ProjectMembers.AddMembers;
using KanbanCore.Application.Features.ProjectMembers.AddMembersBulk;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api
{
    public sealed class ProjectMembershipLimitEndpointsTests : ApiEndpointTestBase
    {
        public ProjectMembershipLimitEndpointsTests(PostgresContainerFixture postgres) : base(postgres) { }

        [Theory]
        [InlineData(null, 5)]
        [InlineData("1", 1)]
        [InlineData("8", 8)]
        public async Task MembershipLimit_ShouldApplyToSingleBulkAndRejoin_WhileExcludingOwnedProjects(
            string? configuredLimit, int expectedLimit)
        {
            var overrides = new Dictionary<string, string?>();
            if (configuredLimit is not null)
                overrides["Projects:MaxMembershipsPerUser"] = configuredLimit;
            await using var factory = new KanbanApiFactory(ConnectionString, configurationOverrides: overrides);
            using var client = CreateClient(factory);
            var owner = await RegisterAsync(client);
            var member = await RegisterAsync(client);

            // Ownership consumes no joined-membership slots, even when the limit is one.
            Authenticate(client, member.Token);
            await CreateProjectAsync(client, "Owned before joining");
            Authenticate(client, owner.Token);
            var formerProject = await CreateProjectAsync(client, "Former membership");
            (await client.PostAsJsonAsync($"/api/projects/{formerProject.Id}/members",
                new AddProjectMemberRequest(member.UserId))).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await client.DeleteAsync($"/api/projects/{formerProject.Id}/members/{member.UserId}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);

            var joinedProjectIds = new List<Guid>();
            for (var index = 0; index < expectedLimit; index++)
            {
                var project = await CreateProjectAsync(client, $"Joined {index}");
                joinedProjectIds.Add(project.Id);
                if (index % 2 == 0)
                {
                    (await client.PostAsJsonAsync($"/api/projects/{project.Id}/members",
                        new AddProjectMemberRequest(member.UserId))).StatusCode.Should().Be(HttpStatusCode.NoContent);
                }
                else
                {
                    var added = await PostJsonAsync<AddProjectMembersResponse>(client,
                        $"/api/projects/{project.Id}/members/bulk",
                        new AddProjectMembersRequest(new[] { member.UserId }));
                    added.Results.Should().ContainSingle().Which.Status.Should().Be(AddProjectMemberStatus.Added);
                }
            }

            var extra = await CreateProjectAsync(client, "Over the limit");
            var rejected = await client.PostAsJsonAsync($"/api/projects/{extra.Id}/members",
                new AddProjectMemberRequest(member.UserId));
            rejected.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await rejected.Content.ReadAsStringAsync()).Should().Contain("User has reached the maximum number of projects.");

            var bulk = await PostJsonAsync<AddProjectMembersResponse>(client,
                $"/api/projects/{extra.Id}/members/bulk",
                new AddProjectMembersRequest(new[] { member.UserId }));
            bulk.Results.Should().ContainSingle().Which.Status.Should().Be(AddProjectMemberStatus.ProjectLimitReached);
            (await client.PatchAsync($"/api/projects/{formerProject.Id}/members/{member.UserId}/reactivate", null))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var available = await GetJsonAsync<PagedResponse<AvailableUserDto>>(client,
                $"/api/projects/{extra.Id}/members/available-users?search={member.Username}");
            available.Items.Should().NotContain(user => user.Id == member.UserId);

            Authenticate(client, member.Token);
            await CreateProjectAsync(client, "Owned while at the joined limit");

            Authenticate(client, owner.Token);
            (await client.DeleteAsync($"/api/projects/{joinedProjectIds[0]}/members/{member.UserId}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await client.PatchAsync($"/api/projects/{formerProject.Id}/members/{member.UserId}/reactivate", null))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);

            await using var db = CreateKanbanDbContext();
            (await db.ProjectMembers.CountAsync(m => m.UserId == member.UserId && m.IsActive &&
                m.Project.IsActive && m.Project.OwnerUserId != member.UserId)).Should().Be(expectedLimit);
            (await db.ProjectMembers.AnyAsync(m => m.ProjectId == extra.Id && m.UserId == member.UserId))
                .Should().BeFalse();
        }

        [Fact]
        public async Task ReducingMembershipLimit_ShouldPreserveExistingMembershipsAndRejectFurtherAdditions()
        {
            await using var originalFactory = new KanbanApiFactory(ConnectionString,
                configurationOverrides: new Dictionary<string, string?> { ["Projects:MaxMembershipsPerUser"] = "3" });
            using var originalClient = CreateClient(originalFactory);
            var owner = await RegisterAsync(originalClient);
            var member = await RegisterAsync(originalClient);
            Authenticate(originalClient, owner.Token);

            for (var index = 0; index < 2; index++)
            {
                var project = await CreateProjectAsync(originalClient, $"Existing {index}");
                (await originalClient.PostAsJsonAsync($"/api/projects/{project.Id}/members",
                    new AddProjectMemberRequest(member.UserId))).StatusCode.Should().Be(HttpStatusCode.NoContent);
            }

            await using var db = CreateKanbanDbContext();
            var before = await db.ProjectMembers.AsNoTracking().Where(m => m.UserId == member.UserId).ToListAsync();
            await originalFactory.DisposeAsync();

            await using var reducedFactory = new KanbanApiFactory(ConnectionString,
                configurationOverrides: new Dictionary<string, string?> { ["Projects:MaxMembershipsPerUser"] = "1" });
            using var reducedClient = CreateClient(reducedFactory);
            Authenticate(reducedClient, owner.Token);
            var extra = await CreateProjectAsync(reducedClient, "After reduction");
            (await reducedClient.PostAsJsonAsync($"/api/projects/{extra.Id}/members",
                new AddProjectMemberRequest(member.UserId))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var after = await db.ProjectMembers.AsNoTracking().Where(m => m.UserId == member.UserId).ToListAsync();
            after.Should().BeEquivalentTo(before);
            after.Should().HaveCount(2).And.OnlyContain(m => m.IsActive);
        }

        private static Task<CreateProjectResponse> CreateProjectAsync(HttpClient client, string name)
            => PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest(name, "Membership limit test"));
    }
}
