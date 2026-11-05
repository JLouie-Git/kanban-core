using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Users.GetAll;
using KanbanCore.IntegrationTests.Fixtures;
using KanbanCore.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class AdminUsersEndpointsTests : ApiEndpointTestBase
    {
        public AdminUsersEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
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
