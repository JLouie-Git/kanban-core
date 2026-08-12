using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.Update;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class MeEndpointsTests : ApiEndpointTestBase
    {
        public MeEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task MeEndpoints_ShouldGetUpdateAndChangePasswordThroughHttp()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            var user = await RegisterAsync(client);
            Authenticate(client, user.Token);

            var profile = await client.GetFromJsonAsync<GetMyProfileResponse>("/me");
            profile.Should().NotBeNull();
            profile!.Email.Should().Be(user.Email);
            profile.ConcurrencyStamp.Should().NotBeNullOrWhiteSpace();

            var update = await client.PutAsJsonAsync(
                "/me",
                new UpdateMyProfileRequest(
                    user.Email,
                    user.Username,
                    "Integration User",
                    "09123456789",
                    profile.ConcurrencyStamp!));

            update.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var changePassword = await client.PostAsJsonAsync(
                "/me/change-password",
                new ChangeMyPasswordRequest(Password, ChangedPassword));

            changePassword.StatusCode.Should().Be(HttpStatusCode.NoContent);

            using var refreshRequest = new HttpRequestMessage(HttpMethod.Post, "/auth/refresh");
            refreshRequest.Headers.Add("Origin", "https://localhost");
            var refreshWithPrePasswordChangeCookie = await client.SendAsync(refreshRequest);
            refreshWithPrePasswordChangeCookie.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            var login = await LoginAsync(client, user.Username, ChangedPassword);
            login.Token.Should().NotBeNullOrWhiteSpace();
        }

        [Fact]
        public async Task MeEndpoints_ShouldRejectBearerToken_WhenUserWasDeactivatedAfterTokenIssued()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            var user = await RegisterAsync(client);
            Authenticate(client, user.Token);

            await using (var db = CreateAppDbContext())
            {
                var storedUser = await db.Users.SingleAsync(x => x.Id == user.UserId);
                storedUser.Deactivate();
                await db.SaveChangesAsync();
            }

            var response = await client.GetAsync("/me");

            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }
}
