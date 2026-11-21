using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Users.GetAll;
using KanbanCore.Application.Features.Admin.Users.GetStatistics;
using KanbanCore.IntegrationTests.Fixtures;
using KanbanCore.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class AdminUsersEndpointsTests : ApiEndpointTestBase
    {
        private const string UserStatisticsEndpoint = "/api/admin/users/statistics";

        public AdminUsersEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task GetStatistics_ShouldIncludeAdministratorAndReflectDeactivationAndReactivation()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);
            var user = await RegisterAsync(client);
            var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
            Authenticate(client, admin.Token);

            using var response = await client.GetAsync(UserStatisticsEndpoint);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Headers.CacheControl.Should().NotBeNull();
            response.Headers.CacheControl!.NoStore.Should().BeTrue();
            var statistics = await response.Content.ReadFromJsonAsync<JsonElement>();
            statistics.GetProperty("totalUsers").GetInt64().Should().Be(2);
            statistics.GetProperty("activeUsers").GetInt64().Should().Be(2);
            statistics.GetProperty("deactivatedUsers").GetInt64().Should().Be(0);

            using var deactivate = await client.DeleteAsync($"/api/admin/users/{user.UserId}");
            deactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await GetJsonAsync<UserAccountStatisticsDto>(client, UserStatisticsEndpoint))
                .Should().Be(new UserAccountStatisticsDto(2, 1, 1));

            using var reactivate = await client.PatchAsync($"/api/admin/users/{user.UserId}/reactivate", null);
            reactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await GetJsonAsync<UserAccountStatisticsDto>(client, UserStatisticsEndpoint))
                .Should().Be(new UserAccountStatisticsDto(2, 2, 0));
        }

        [Fact]
        public async Task GetStatistics_ShouldRequireAnAuthenticatedActiveAdministrator()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            using var anonymous = await client.GetAsync(UserStatisticsEndpoint);
            anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            var user = await RegisterAsync(client);
            Authenticate(client, user.Token);
            using var nonAdmin = await client.GetAsync(UserStatisticsEndpoint);
            nonAdmin.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
            Authenticate(client, admin.Token);

            await using var db = CreateAppDbContext();
            var account = await db.Users.SingleAsync(account => account.UserName == "Administrator");
            account.Deactivate();
            await db.SaveChangesAsync();

            using var inactiveAdmin = await client.GetAsync(UserStatisticsEndpoint);
            inactiveAdmin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        [Fact]
        public async Task AdminUserEndpoints_ShouldRejectNonAdminAndManageUsersThroughHttp()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            var user = await RegisterAsync(client);
            Authenticate(client, user.Token);

            var forbidden = await client.GetAsync("/api/admin/users?page=1&pageSize=20");
            forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
            Authenticate(client, admin.Token);

            var users = await client.GetFromJsonAsync<PagedResponse<UserDetailsDto>>("/api/admin/users?page=1&pageSize=20");
            users.Should().NotBeNull();
            users!.Items.Should().Contain(x => x.UserId == user.UserId);

            var deactivate = await client.DeleteAsync($"/api/admin/users/{user.UserId}");
            deactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);

            await using (var inactiveDb = CreateAppDbContext()) {
                var administrator = await inactiveDb.Users.SingleAsync(account => account.UserName == "Administrator");
                var history = await inactiveDb.AccountActivities.Where(activity => activity.UserId == user.UserId).ToListAsync();
                history.Should().ContainSingle().Which.EventType.Should().Be(ActivityEventType.UserAccountDeactivated);
                history[0].ActorUserId.Should().Be(administrator.Id);
                (await inactiveDb.AccountActivities.AnyAsync(activity => activity.UserId == administrator.Id)).Should().BeFalse();
            }

            var reactivate = await client.PatchAsync($"/api/admin/users/{user.UserId}/reactivate", null);
            reactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);

            await using var db = CreateAppDbContext();
            var adminId = await db.Users.Where(account => account.UserName == "Administrator").Select(account => account.Id).SingleAsync();
            var accountHistory = await db.AccountActivities.Where(activity => activity.UserId == user.UserId).ToListAsync();
            accountHistory.Select(activity => activity.EventType).Should().BeEquivalentTo(
                [ActivityEventType.UserAccountDeactivated, ActivityEventType.UserAccountActivated]);
            accountHistory.Should().OnlyContain(activity => activity.ActorUserId == adminId);
            (await db.AccountActivities.AnyAsync(activity => activity.UserId == adminId)).Should().BeFalse();
            await using var kanban = CreateKanbanDbContext();
            (await kanban.Activities.CountAsync()).Should().Be(0);
        }
    }
}
