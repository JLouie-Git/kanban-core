using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Users.GetAll;
using KanbanCore.IntegrationTests.Fixtures;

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

            var reactivate = await client.PatchAsync($"/api/admin/users/{user.UserId}/reactivate", null);
            reactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
    }
}
