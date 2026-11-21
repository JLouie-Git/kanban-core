using KanbanCore.Infrastructure.Options;
using System.Net;
using System.Data.Common;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class AccountLockoutTests : ApiEndpointTestBase
{
    private const string Username = "lockout-user";
    private const string Email = "lockout@example.test";

    public AccountLockoutTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(0)]
    [InlineData(63)]
    public async Task ExpiredBeforeSaveReturns_ShouldStillRecordPersistedLockout(int initialLevel)
    {
        var events = new RecordedSecurityEvents();
        await using var baseFactory = new KanbanApiFactory(ConnectionString, configurationOverrides:
            new Dictionary<string, string?>
            {
                ["Authentication:Lockout:MaxFailedAccessAttempts"] = "2",
                ["Authentication:Lockout:InitialDuration"] = "00:00:00.001",
                ["Authentication:Lockout:MaximumDuration"] = "00:00:00.001"
            });
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<ISecurityEventWriter>(events);
            services.AddDbContext<AppDbContext>(options => options.AddInterceptors(new WaitForLockoutExpiry()));
        }));
        await SeedAsync(factory);
        using var scope = factory.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await manager.FindByNameAsync(Username))!;
        user.LockoutLevel = initialLevel;
        (await manager.UpdateAsync(user)).Succeeded.Should().BeTrue();

        (await manager.AccessFailedAsync(user)).Succeeded.Should().BeTrue();
        events.Events.Should().BeEmpty();
        (await manager.AccessFailedAsync(user)).Succeeded.Should().BeTrue();

        user.LockoutEnd.Should().BeOnOrBefore(DateTimeOffset.UtcNow);
        var persisted = await ReadAsync(factory);
        persisted.AccessFailedCount.Should().Be(0);
        persisted.LockoutEnd.Should().BeCloseTo(user.LockoutEnd!.Value, TimeSpan.FromMicroseconds(1));
        // The next below-threshold attempt must not re-log the previous expired lockout.
        (await manager.AccessFailedAsync(user)).Succeeded.Should().BeTrue();
        events.Events.Should().ContainSingle().Which.Should().Be(new SecurityEvent(SecurityAction.AccountLockedOut,
            SecurityOutcome.Succeeded, user.Id, null, null, 2, user.LockoutEnd));
    }

    private sealed class RecordedSecurityEvents : ISecurityEventWriter
    {
        public List<SecurityEvent> Events { get; } = [];
        public void Write(SecurityEvent securityEvent) => Events.Add(securityEvent);
    }

    private sealed class WaitForLockoutExpiry : SaveChangesInterceptor
    {
        public override async ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            var expiry = eventData.Context!.ChangeTracker.Entries<ApplicationUser>()
                .Select(entry => entry.Entity.LockoutEnd).FirstOrDefault();
            // Force the exact interleaving: persistence completes, then expiry, then logging.
            while (expiry > DateTimeOffset.UtcNow)
                await Task.Delay(TimeSpan.FromMilliseconds(1), cancellationToken);
            return result;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClientDisconnect_ShouldNotCancelFailedAttemptPersistence(bool disconnectDuringSave)
    {
        using var requestAborted = new CancellationTokenSource();
        var disconnect = new DisconnectDuringSave(requestAborted);
        await using var baseFactory = CreateFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddDbContext<AppDbContext>(options => options.AddInterceptors(disconnect))));
        await SeedAsync(factory);

        using (var scope = factory.Services.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await manager.FindByNameAsync(Username))!;
            var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            accessor.HttpContext = new DefaultHttpContext { RequestAborted = requestAborted.Token };
            try
            {
                if (disconnectDuringSave)
                    disconnect.Armed = true;
                else
                    requestAborted.Cancel();

                (await manager.AccessFailedAsync(user)).Succeeded.Should().BeTrue();
                (await manager.AccessFailedAsync(user)).Succeeded.Should().BeTrue();
                requestAborted.IsCancellationRequested.Should().BeTrue();

                // Other Identity operations must still observe request cancellation.
                Func<Task> lookup = () => manager.FindByNameAsync(Username);
                await lookup.Should().ThrowAsync<OperationCanceledException>();
            }
            finally
            {
                accessor.HttpContext = null;
            }
        }

        var persisted = await ReadAsync(factory);
        persisted.AccessFailedCount.Should().Be(0);
        persisted.LockoutLevel.Should().Be(1);
        persisted.LockoutEnd.Should().BeAfter(DateTimeOffset.UtcNow);
    }

    private sealed class DisconnectDuringSave : SaveChangesInterceptor
    {
        private readonly CancellationTokenSource _requestAborted;

        public DisconnectDuringSave(CancellationTokenSource requestAborted)
        {
            _requestAborted = requestAborted;
        }

        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Armed)
            {
                Armed = false;
                _requestAborted.Cancel();
                cancellationToken.CanBeCanceled.Should().BeTrue();
                cancellationToken.IsCancellationRequested.Should().BeFalse();
            }
            return ValueTask.FromResult(result);
        }
    }

    [Theory]
    [InlineData(false, 2, 0, false, false, false)]
    [InlineData(false, 1, 0, false, false, false)]
    [InlineData(true, 2, 1, false, false, false)]
    [InlineData(true, 1, 0, true, false, false)]
    [InlineData(true, 1, 0, true, true, false)]
    [InlineData(true, 1, 0, true, false, true)]
    [InlineData(false, 1, 0, false, false, false, true)]
    [InlineData(true, 2, 1, false, false, false, true)]
    [InlineData(true, 1, 0, true, false, false, true)]
    [InlineData(true, 1, 0, true, true, false, true)]
    [InlineData(true, 1, 0, true, false, true, true)]
    public async Task UncertainFailure_ShouldNotReplayFailedLoginWrite(
        bool afterWrite, int threshold, int expectedCount, bool expectedLocked,
        bool verificationFails, bool stampReplaced, bool timeout = false)
    {
        var fault = new FailedLoginWriteFault(afterWrite, verificationFails, async () =>
        {
            if (stampReplaced)
            {
                await using var otherDb = CreateAppDbContext();
                await otherDb.Users.Where(u => u.UserName == Username)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.ConcurrencyStamp, Guid.NewGuid().ToString()));
            }
        }, timeout);
        var events = new RecordedSecurityEvents();
        await using var baseFactory = new KanbanApiFactory(ConnectionString, configurationOverrides:
            new Dictionary<string, string?> { ["Authentication:Lockout:MaxFailedAccessAttempts"] = threshold.ToString() });
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<ISecurityEventWriter>(events);
            services.AddDbContext<AppDbContext>(options => options.AddInterceptors(fault));
        }));
        await SeedAsync(factory);
        fault.Arm();
        using var client = factory.CreateClient(new()
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });
        client.DefaultRequestHeaders.Add("Origin", "https://localhost");

        if (timeout)
        {
            using var scope = factory.Services.CreateScope();
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var attemptedUser = (await manager.FindByNameAsync(Username))!;
            Func<Task> attempt = () => manager.AccessFailedAsync(attemptedUser);
            await attempt.Should().ThrowAsync<OperationCanceledException>();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Entry(attemptedUser).State.Should().Be(EntityState.Detached);
            await db.SaveChangesAsync();
            // The expired write token must not leak into subsequent Identity operations.
            (await manager.FindByNameAsync(Username)).Should().NotBeNull();
        }
        else
            await AssertGenericFailureAsync(client, new(Username, "WrongPassword123!"));

        fault.UpdateCommands.Should().Be(1, "an uncertain write must never be replayed");
        var user = await ReadAsync(factory);
        user.AccessFailedCount.Should().Be(expectedCount);
        user.LockoutLevel.Should().Be(expectedLocked ? 1 : 0);
        (user.LockoutEnd > DateTimeOffset.UtcNow).Should().Be(expectedLocked);
        if (expectedLocked)
        {
            user.LockoutEnd.Should().BeCloseTo(fault.PersistedLockoutEnd!.Value, TimeSpan.FromMicroseconds(1));
        }
        if (expectedLocked && !verificationFails && !stampReplaced)
        {
            events.Events.Where(e => e.Action == SecurityAction.AccountLockedOut).Should().ContainSingle()
                .Which.Should().Be(new SecurityEvent(SecurityAction.AccountLockedOut, SecurityOutcome.Succeeded,
                    user.Id, FailedAttemptCount: threshold, LockoutEnd: user.LockoutEnd));
        }
        else
            events.Events.Should().NotContain(e => e.Action == SecurityAction.AccountLockedOut);

        // The fault applies only to the failed-login write. A subsequent request
        // can still use the normal Identity path after the database recovers.
        if (!expectedLocked)
        {
            await AttemptAsync(factory, correct: true);
            (await ReadAsync(factory)).AccessFailedCount.Should().Be(0);
        }
    }

    private sealed class FailedLoginWriteFault : DbCommandInterceptor
    {
        private bool _failVerification;

        private readonly bool _afterWrite;
        private readonly bool _verificationFails;
        private readonly Func<Task> _afterUpdate;
        private readonly bool _timeout;

        public FailedLoginWriteFault(
            bool afterWrite,
            bool verificationFails,
            Func<Task> afterUpdate,
            bool timeout)
        {
            _afterWrite = afterWrite;
            _verificationFails = verificationFails;
            _afterUpdate = afterUpdate;
            _timeout = timeout;
        }

        public bool Armed { get; private set; }
        public int UpdateCommands { get; private set; }
        public DateTimeOffset? PersistedLockoutEnd { get; private set; }
        public void Arm()
        {
            UpdateCommands = 0;
            Armed = true;
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (_failVerification && command.CommandText.Contains("SELECT", StringComparison.Ordinal))
            {
                _failVerification = false;
                throw new NpgsqlException("Simulated unavailable verification read.", new IOException());
            }
            if (command.CommandText.Contains("UPDATE \"AspNetUsers\"", StringComparison.Ordinal))
            {
                UpdateCommands++;
                if (Armed && !_afterWrite)
                {
                    Armed = false;
                    if (_timeout)
                        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    throw new NpgsqlException("Simulated connection failure before UPDATE.", new IOException());
                }
            }
            return result;
        }

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (Armed && _afterWrite && command.CommandText.Contains("UPDATE \"AspNetUsers\"", StringComparison.Ordinal))
            {
                Armed = false;
                PersistedLockoutEnd = eventData.Context!.ChangeTracker.Entries<ApplicationUser>().Single().Entity.LockoutEnd;
                await result.DisposeAsync();
                await _afterUpdate();
                _failVerification = _verificationFails;
                if (_timeout)
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                throw new NpgsqlException("Simulated lost acknowledgement after UPDATE.", new IOException());
            }
            return result;
        }
    }

    [Fact]
    public async Task PersistentConcurrencyConflicts_ShouldStop_AndRejectLoginWithoutSavingPartialState()
    {
        var conflicts = new RepeatedConcurrencyConflicts();
        await using var baseFactory = CreateFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddDbContext<AppDbContext>(options => options.AddInterceptors(conflicts))));
        await SeedAsync(factory);
        conflicts.Armed = true;

        await AttemptAsync(factory).WaitAsync(TimeSpan.FromSeconds(15));

        conflicts.SaveAttempts.Should().Be(5, "persistent contention must have a bounded number of save attempts");
        var user = await ReadAsync(factory);
        user.AccessFailedCount.Should().Be(0);
        user.LockoutLevel.Should().Be(0);
        user.LockoutEnd.Should().BeNull();
    }

    private sealed class RepeatedConcurrencyConflicts : SaveChangesInterceptor
    {
        public bool Armed { get; set; }
        public int SaveAttempts { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Armed && eventData.Context!.ChangeTracker.Entries<ApplicationUser>()
                .Any(entry => entry.State == EntityState.Modified))
            {
                SaveAttempts++;
                throw new DbUpdateConcurrencyException("Simulated concurrent account update.");
            }
            return ValueTask.FromResult(result);
        }
    }

    [Theory]
    [InlineData("password")]
    [InlineData("deactivate")]
    [InlineData("disable-lockout")]
    [InlineData("delete")]
    public async Task FailedAttempt_ShouldNotReplay_AfterConcurrentAccountChange(string change)
    {
        var pause = new PausedUserUpdate();
        await using var baseFactory = CreateFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddDbContext<AppDbContext>(options => options.AddInterceptors(pause))));
        await SeedAsync(factory);
        pause.Arm();
        var attempt = AttemptAsync(factory);
        try
        {
            await pause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
            using var scope = factory.Services.CreateScope();
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await manager.FindByNameAsync(Username))!;
            IdentityResult changed;
            switch (change)
            {
                case "password":
                    changed = await manager.ChangePasswordAsync(user, Password, "NewPassword123!");
                    break;
                case "deactivate":
                    user.Deactivate();
                    changed = await manager.UpdateAsync(user);
                    break;
                case "disable-lockout":
                    changed = await manager.SetLockoutEnabledAsync(user, false);
                    break;
                default:
                    changed = await manager.DeleteAsync(user);
                    break;
            }
            changed.Succeeded.Should().BeTrue();
        }
        finally
        {
            pause.Release.TrySetResult();
        }
        await attempt.WaitAsync(TimeSpan.FromSeconds(15));

        using var verifyScope = factory.Services.CreateScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var persisted = await verify.FindByNameAsync(Username);
        if (change == "delete")
        {
            persisted.Should().BeNull();
            return;
        }
        persisted.Should().NotBeNull();
        persisted!.AccessFailedCount.Should().Be(0);
        persisted.LockoutLevel.Should().Be(0);
        persisted.LockoutEnd.Should().BeNull();
        if (change == "password")
            (await verify.CheckPasswordAsync(persisted, "NewPassword123!")).Should().BeTrue();
        if (change == "deactivate")
            persisted.IsActive.Should().BeFalse();
        if (change == "disable-lockout")
            persisted.LockoutEnabled.Should().BeFalse();
    }

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(2, 0, true)]
    [InlineData(3, 2, false)]
    public async Task ConcurrentWrongPasswords_ShouldPreserveFailures_WithoutExtendingAnExistingLockout(
        int threshold, int expectedFailures, bool expectedLocked)
    {
        var barrier = new ConcurrentUserUpdateBarrier();
        await using var baseFactory = new KanbanApiFactory(ConnectionString, configurationOverrides:
            new Dictionary<string, string?> { ["Authentication:Lockout:MaxFailedAccessAttempts"] = threshold.ToString() });
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddDbContext<AppDbContext>(options => options.AddInterceptors(barrier))));
        await SeedAsync(factory);
        barrier.Arm();

        // Hold both updates until both requests have read and checked the old account.
        await Task.WhenAll(AttemptAsync(factory), AttemptAsync(factory, identifier: Email))
            .WaitAsync(TimeSpan.FromSeconds(30));

        var user = await ReadAsync(factory);
        user.AccessFailedCount.Should().Be(expectedFailures);
        user.LockoutLevel.Should().Be(expectedLocked ? 1 : 0);
        (user.LockoutEnd > DateTimeOffset.UtcNow).Should().Be(expectedLocked);
        if (threshold == 1)
            barrier.UpdateCount.Should().Be(2, "the losing attempt must not extend an existing lockout");
        else
            barrier.UpdateCount.Should().Be(3, "the losing attempt must retry its unsaved failure");
    }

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

    private static async Task SeedAsync(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var result = await manager.CreateAsync(new ApplicationUser { UserName = Username, Email = Email }, Password);
        result.Succeeded.Should().BeTrue();
    }

    private static async Task<ApplicationUser> ReadAsync(WebApplicationFactory<Program> factory)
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

    private static async Task AttemptAsync(WebApplicationFactory<Program> factory, bool correct = false, string identifier = Username)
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

    private sealed class ConcurrentUserUpdateBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _bothReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _armed;
        private int _updateCount;
        public int UpdateCount => _updateCount;
        public void Arm() => _armed = true;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (_armed && command.CommandText.Contains("UPDATE \"AspNetUsers\"", StringComparison.Ordinal))
            {
                var count = Interlocked.Increment(ref _updateCount);
                if (count == 2)
                    _bothReady.TrySetResult();
                if (count <= 2)
                    await _bothReady.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }
            return result;
        }
    }

    private sealed class PausedUserUpdate : DbCommandInterceptor
    {
        private int _armed;
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Arm() => _armed = 1;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("UPDATE \"AspNetUsers\"", StringComparison.Ordinal) &&
                Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Reached.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }
            return result;
        }
    }

    private static async Task AssertGenericFailureAsync(HttpClient client, LoginRequest request)
    {
        using var response = await client.PostAsJsonAsync("/api/auth/login", request);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("Invalid credentials.");
        body.Should().NotContainEquivalentOf("locked");
        response.Headers.Contains("Set-Cookie").Should().BeFalse();
    }
}
