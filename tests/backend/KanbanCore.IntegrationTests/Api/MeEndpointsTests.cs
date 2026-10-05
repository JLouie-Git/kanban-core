using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.Update;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class MeEndpointsTests : ApiEndpointTestBase
    {
        public MeEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ChangeEmail_RequiresCorrectPassword_AndResetsVerification(bool correctPassword)
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);
            var account = await RegisterAsync(client);
            Authenticate(client, account.Token);
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<KanbanCore.Infrastructure.Persistence.AppDbContext>();
                var user = await db.Users.SingleAsync(u => u.Id == account.UserId);
                user.EmailConfirmed = true;
                await db.SaveChangesAsync();
            }
            var profile = (await client.GetFromJsonAsync<GetMyProfileResponse>("/api/me"))!;
            var nextEmail = $"changed-{Guid.NewGuid():N}@example.test";
            using var response = await client.PostAsJsonAsync("/api/me/change-email",
                new KanbanCore.Application.Features.Me.ChangeEmail.ChangeMyEmailRequest(nextEmail,
                    correctPassword ? Password : "wrong-password", profile.ConcurrencyStamp!));
            response.StatusCode.Should().Be(correctPassword ? HttpStatusCode.NoContent : HttpStatusCode.BadRequest);
            var updated = (await client.GetFromJsonAsync<GetMyProfileResponse>("/api/me"))!;
            updated.Email.Should().Be(correctPassword ? nextEmail : account.Email);
            updated.EmailConfirmed.Should().Be(!correctPassword);
            if (!correctPassword) updated.ConcurrencyStamp.Should().Be(profile.ConcurrencyStamp);
        }

        [Fact]
        public async Task ProfileUpdate_RejectsEmailInItsBody()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);
            var account = await RegisterAsync(client);
            Authenticate(client, account.Token);
            var profile = (await client.GetFromJsonAsync<GetMyProfileResponse>("/api/me"))!;
            using var response = await client.PutAsJsonAsync("/api/me", new
            {
                email = "bypass@example.test", userName = account.Username,
                displayName = "Changed", phoneNumber = "09123456789", concurrencyStamp = profile.ConcurrencyStamp
            });
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await client.GetFromJsonAsync<GetMyProfileResponse>("/api/me"))!.Email.Should().Be(account.Email);
        }

        [Theory]
        [InlineData("invalid-email", "valid", HttpStatusCode.BadRequest)]
        [InlineData("next@example.test", "stale", HttpStatusCode.Conflict)]
        [InlineData("same", "valid", HttpStatusCode.BadRequest)]
        public async Task ChangeEmail_RejectsInvalidUnchangedAndStaleRequests(string email, string stamp, HttpStatusCode expected)
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);
            var account = await RegisterAsync(client);
            Authenticate(client, account.Token);
            var profile = (await client.GetFromJsonAsync<GetMyProfileResponse>("/api/me"))!;
            using var response = await client.PostAsJsonAsync("/api/me/change-email",
                new KanbanCore.Application.Features.Me.ChangeEmail.ChangeMyEmailRequest(
                    email == "same" ? account.Email : email, Password,
                    stamp == "valid" ? profile.ConcurrencyStamp! : "stale-stamp"));
            response.StatusCode.Should().Be(expected);
            var updated = (await client.GetFromJsonAsync<GetMyProfileResponse>("/api/me"))!;
            updated.Email.Should().Be(account.Email);
            updated.ConcurrencyStamp.Should().Be(profile.ConcurrencyStamp);
        }

        [Fact]
        public async Task MeEndpoints_ShouldGetUpdateAndChangePasswordThroughHttp()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            var user = await RegisterAsync(client);
            Authenticate(client, user.Token);

            var profile = await client.GetFromJsonAsync<GetMyProfileResponse>("/api/me");
            profile.Should().NotBeNull();
            profile!.Email.Should().Be(user.Email);
            profile.ConcurrencyStamp.Should().NotBeNullOrWhiteSpace();

            var update = await client.PutAsJsonAsync(
                "/api/me",
                new UpdateMyProfileRequest(
                    user.Username,
                    "Integration User",
                    "09123456789",
                    profile.ConcurrencyStamp!));

            update.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var changePassword = await client.PostAsJsonAsync(
                "/api/me/change-password",
                new ChangeMyPasswordRequest(Password, ChangedPassword));

            changePassword.StatusCode.Should().Be(HttpStatusCode.NoContent);
            using var oldAccess = await client.GetAsync("/api/me");
            oldAccess.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            using var refreshRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
            refreshRequest.Headers.Add("Origin", "https://localhost");
            var refreshWithPrePasswordChangeCookie = await client.SendAsync(refreshRequest);
            refreshWithPrePasswordChangeCookie.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            var login = await LoginAsync(client, user.Username, ChangedPassword);
            login.Token.Should().NotBeNullOrWhiteSpace();
            Authenticate(client, login.Token);
            using var newAccess = await client.GetAsync("/api/me");
            newAccess.StatusCode.Should().Be(HttpStatusCode.OK);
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

            var response = await client.GetAsync("/api/me");

            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }
}
