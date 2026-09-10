using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class AccountLockoutTests(PostgresContainerFixture postgres) : ApiEndpointTestBase(postgres)
{
    private const string Username = "lockout-user";
    private const string Email = "lockout@example.test";

    [Theory]
    [InlineData("MaxFailedAccessAttempts", "0")]
    [InlineData("InitialDuration", "00:00:00")]
    [InlineData("MaximumDuration", "00:01:00")]
    [InlineData("MaximumDuration", "366.00:00:00")]
    public void InvalidLockoutConfiguration_ShouldBeRejected(string setting, string value)
    {
        using var factory = new KanbanApiFactory(ConnectionString, configurationOverrides:
            new Dictionary<string, string?> { [$"Authentication:Lockout:{setting}"] = value });
        Action resolve = () => _ = factory.Services.GetRequiredService<IOptions<AccountLockoutOptions>>().Value;
        resolve.Should().Throw<OptionsValidationException>();
    }

    private KanbanApiFactory CreateFactory() => new(ConnectionString, configurationOverrides:
        new Dictionary<string, string?>
        {
            ["Authentication:Lockout:MaxFailedAccessAttempts"] = "2",
            ["Authentication:Lockout:InitialDuration"] = "00:01:00",
            ["Authentication:Lockout:MaximumDuration"] = "00:03:00",
            ["RateLimiting:Auth:Login:PermitLimit"] = "100"
        });

    private static async Task SeedAsync(KanbanApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var result = await manager.CreateAsync(new ApplicationUser { UserName = Username, Email = Email }, Password);
        result.Succeeded.Should().BeTrue();
    }

    private static async Task<ApplicationUser> ReadAsync(KanbanApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AsNoTracking()
            .SingleAsync(u => u.UserName == Username);
    }

    private static async Task ExpireAsync(KanbanApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await manager.FindByNameAsync(Username))!;
        (await manager.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(-1))).Succeeded.Should().BeTrue();
    }

    private static async Task AttemptAsync(KanbanApiFactory factory, bool correct = false, string identifier = Username)
    {
        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IAuthService>();
        Func<Task> attempt = async () => await service.VerifyLoginCredentialsAsync(
            new LoginRequest(identifier, correct ? Password : "WrongPassword123!"));
        if (correct)
            await attempt();
        else
            await attempt.Should().ThrowAsync<InvalidCredentialsException>().WithMessage("Invalid credentials.");
    }

    [Fact]
    public async Task FailedAttempts_ShouldPersist_AndEscalateLockoutsUpToConfiguredMaximum()
    {
        await using var factory = CreateFactory();
        await SeedAsync(factory);

        foreach (var minutes in new[] { 1, 2, 3, 3 })
        {
            await AttemptAsync(factory);
            (await ReadAsync(factory)).AccessFailedCount.Should().Be(1);
            var before = DateTimeOffset.UtcNow;
            await AttemptAsync(factory, identifier: Email);
            var locked = await ReadAsync(factory);
            locked.AccessFailedCount.Should().Be(0);
            locked.LockoutEnd.Should().BeOnOrAfter(before.AddMinutes(minutes));
            locked.LockoutEnd.Should().BeOnOrBefore(DateTimeOffset.UtcNow.AddMinutes(minutes));

            using var scope = factory.Services.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IAuthService>();
            Func<Task> correctWhileLocked = async () => await service.VerifyLoginCredentialsAsync(new(Username, Password));
            await correctWhileLocked.Should().ThrowAsync<InvalidCredentialsException>().WithMessage("Invalid credentials.");
            await AttemptAsync(factory);
            var unchanged = await ReadAsync(factory);
            unchanged.LockoutEnd.Should().Be(locked.LockoutEnd);
            unchanged.LockoutLevel.Should().Be(locked.LockoutLevel);
            unchanged.AccessFailedCount.Should().Be(0);
            await ExpireAsync(factory);
        }
    }

    [Fact]
    public async Task SuccessfulLogin_ShouldResetFailures_AndEscalationAfterExpiration()
    {
        await using var factory = CreateFactory();
        await SeedAsync(factory);
        await AttemptAsync(factory);
        await AttemptAsync(factory, correct: true);
        (await ReadAsync(factory)).AccessFailedCount.Should().Be(0);

        await AttemptAsync(factory);
        await AttemptAsync(factory);
        await ExpireAsync(factory);
        await AttemptAsync(factory, correct: true);
        var reset = await ReadAsync(factory);
        reset.AccessFailedCount.Should().Be(0);
        reset.LockoutLevel.Should().Be(0);
        reset.LockoutEnd.Should().BeNull();

        await AttemptAsync(factory);
        await AttemptAsync(factory);
        var locked = await ReadAsync(factory);
        locked.LockoutLevel.Should().Be(1);
        locked.LockoutEnd.Should().BeOnOrBefore(DateTimeOffset.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task HttpFailures_ShouldUseSameStatusAndMessage_ForMissingWrongInactiveAndLockedAccounts()
    {
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);
        client.DefaultRequestHeaders.Add("Origin", "https://localhost");
        await SeedAsync(factory);
        var cases = new[]
        {
            new LoginRequest("missing", Password),
            new LoginRequest("missing@example.test", Password),
            new LoginRequest(Username, "WrongPassword123!"),
            new LoginRequest(Email, "WrongPassword123!"),
            new LoginRequest(Username, Password)
        };
        foreach (var request in cases)
            await AssertGenericFailureAsync(client, request);

        using var scope = factory.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await manager.FindByNameAsync(Username))!;
        user.Deactivate();
        (await manager.UpdateAsync(user)).Succeeded.Should().BeTrue();
        await AssertGenericFailureAsync(client, new(Username, Password));
    }

    private static async Task AssertGenericFailureAsync(HttpClient client, LoginRequest request)
    {
        using var response = await client.PostAsJsonAsync("/auth/login", request);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("Invalid credentials.");
        body.Should().NotContainEquivalentOf("locked");
        response.Headers.Contains("Set-Cookie").Should().BeFalse();
    }
}
