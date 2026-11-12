using KanbanCore.Domain.Enums;
using System.Text.Json;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Api.HostedServices;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using KanbanCore.IntegrationTests.Api;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using KanbanCore.Application.Features.Auth.Login;
using Npgsql;

namespace KanbanCore.IntegrationTests.Services;

public sealed class RegistrationTests : ApiEndpointTestBase
{
    public RegistrationTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task HttpFlow_RequiresOwnCookieAndOtp_ThenCreatesConfirmedAccountWithoutLogin()
    {
        await using var test = new Harness(ConnectionString);
        using var client = test.Client();
        using var otherClient = test.Client();
        var status = await PostJsonAsync<RegistrationStatus>(client, "/api/auth/register", new { email = "owner@example.test" });
        await test.DeliverNextAsync();
        await using (var db = CreateAppDbContext()) {
            (await db.Users.AnyAsync(x => x.Email == "owner@example.test")).Should().BeFalse();
            var pending = await db.PendingRegistrations.SingleAsync();
            pending.SessionHash.Should().HaveLength(64);
            pending.OtpHash.Should().NotContain(test.Sender.Code());
        }
        var route = $"/api/auth/register/{status.RegistrationId}";
        using var unauthorized = await otherClient.PostAsJsonAsync(route + "/verify", new { otp = test.Sender.Code() });
        unauthorized.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var unauthorizedResend = await otherClient.PostAsync(route + "/resend", null);
        unauthorizedResend.StatusCode.Should().Be(HttpStatusCode.OK);
        await test.DeliverNextAsync();
        test.Sender.Messages.Should().HaveCount(1);
        using var premature = await client.PostAsJsonAsync(route + "/complete", new { username = "owner", password = Password });
        premature.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var verified = await client.PostAsJsonAsync(route + "/verify", new { otp = test.Sender.Code() });
        verified.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var verifiedResend = await client.PostAsync(route + "/resend", null);
        verifiedResend.StatusCode.Should().Be(HttpStatusCode.OK);
        await test.DeliverNextAsync();
        test.Sender.Messages.Should().HaveCount(1);
        using var wrongSession = await otherClient.PostAsJsonAsync(route + "/complete", new { username = "owner", password = Password });
        wrongSession.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var complete = await client.PostAsJsonAsync(route + "/complete", new { username = "owner", password = Password });
        complete.StatusCode.Should().Be(HttpStatusCode.NoContent);
        complete.Headers.GetValues("Set-Cookie").Should().NotContain(x => x.Contains("kanban_core_refresh_token"));
        using var replay = await client.PostAsJsonAsync(route + "/complete", new { username = "owner", password = Password });
        replay.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await using var final = CreateAppDbContext();
        (await final.Users.SingleAsync(x => x.Email == "owner@example.test")).EmailConfirmed.Should().BeTrue();
        (await final.PendingRegistrations.CountAsync()).Should().Be(0);
        var activity = (await final.AccountActivities.ToListAsync()).Should().ContainSingle().Subject;
        activity.EventType.Should().Be(ActivityEventType.UserAccountCreated);
        activity.UserId.Should().Be((await final.Users.SingleAsync(x => x.Email == "owner@example.test")).Id);
        activity.ActorUserId.Should().Be(activity.UserId);
        activity.FieldChanges.Should().BeEmpty();
        JsonSerializer.Serialize(activity).Should().NotContain(Password).And.NotContain(test.Sender.Code());
        (await LoginAsync(client, "owner", Password)).Token.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task SameEmail_AttemptsAreIndependent_AndConcurrentCompletionCreatesOnlyOneAccount()
    {
        await using var test = new Harness(ConnectionString);
        var first = await test.Start("same@example.test");
        var firstCode = test.Sender.Code();
        test.Clock.Advance(TimeSpan.FromSeconds(31));
        var second = await test.Start("SAME@example.test");
        first.Status.RegistrationId.Should().NotBe(second.Status.RegistrationId);
        (await test.Run(service => service.VerifyAsync(second.Status.RegistrationId, first.SessionSecret, firstCode))).Should().BeFalse();
        (await test.Verify(first, firstCode)).Should().BeTrue();
        (await test.Verify(second, test.Sender.Code())).Should().BeTrue();
        var results = await Task.WhenAll(Complete(first, "first"), Complete(second, "second"));
        results.Should().ContainSingle(x => x);
        await using var db = CreateAppDbContext();
        (await db.Users.CountAsync(x => x.NormalizedEmail == "SAME@EXAMPLE.TEST")).Should().Be(1);
        (await db.AccountActivities.CountAsync()).Should().Be(1);
        (await db.PendingRegistrations.CountAsync()).Should().Be(0);

        async Task<bool> Complete(RegistrationStartResult session, string name)
        {
            try {
                await test.Complete(session, name);
                return true;
            } catch (InvalidInputException) {
                return false;
            }
        }
    }

    [Fact]
    public async Task ConcurrentVerification_ConsumesCodeOnce_AndCannotBypassFailureLimit()
    {
        await using var test = new Harness(ConnectionString);
        var first = await test.Start("single@example.test");
        var code = test.Sender.Code();
        var successes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => test.Verify(first, code)));
        successes.Count(x => x).Should().Be(1);

        var second = await test.Start("failures@example.test");
        var wrong = test.Sender.Code() == "000000" ? "000001" : "000000";
        var failures = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => test.Verify(second, wrong)));
        failures.Should().OnlyContain(x => !x);
        (await test.Verify(second, test.Sender.Code())).Should().BeFalse();
        await using var db = CreateAppDbContext();
        (await db.PendingRegistrations.AnyAsync(x => x.Id == second.Status.RegistrationId)).Should().BeFalse();
    }

    [Fact]
    public async Task Resend_RequiresExpiry_IsSerialized_PreservesFailures_AndStopsAtLimit()
    {
        await using var test = new Harness(ConnectionString);
        var session = await test.Start("resend@example.test");
        var oldCode = test.Sender.Code();
        var earlyResend = () => test.Resend(session);
        await earlyResend.Should().ThrowAsync<InvalidInputException>()
            .WithMessage("Your current code hasn't expired yet. Wait for the resend countdown to finish.");
        (await test.Verify(session, oldCode == "000000" ? "000001" : "000000")).Should().BeFalse();
        test.Clock.Advance(TimeSpan.FromMinutes(3));
        (await test.Verify(session, oldCode)).Should().BeFalse();
        var resends = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ => {
            try {
                return await test.Resend(session);
            } catch (InvalidInputException exception) {
                exception.Message.Should().Be("Your current code hasn't expired yet. Wait for the resend countdown to finish.");
                return null;
            }
        }));
        resends.Count(x => x is not null).Should().Be(1);
        test.Sender.Messages.Should().HaveCount(2);
        test.Sender.Code().Should().NotBe(oldCode);
        (await test.Verify(session, oldCode)).Should().BeFalse();
        test.Clock.Advance(TimeSpan.FromMinutes(3));
        (await test.Resend(session)).Should().NotBeNull();
        await using (var db = CreateAppDbContext()) {
            var pending = await db.PendingRegistrations.SingleAsync();
            pending.FailedAttempts.Should().Be(2);
            pending.Resends.Should().Be(2);
        }
        test.Clock.Advance(TimeSpan.FromMinutes(3));
        (await test.Resend(session)).Should().BeNull();
        await test.Run(async service => await ((RegistrationService)service).CleanupAsync());
        await using var final = CreateAppDbContext();
        (await final.PendingRegistrations.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task CompletionWindow_StartsAtVerification_RejectsExpiry_AndCleanupRemovesAbandonedAttempts()
    {
        await using var test = new Harness(ConnectionString);
        var session = await test.Start("expiry@example.test");
        test.Clock.Advance(TimeSpan.FromMinutes(2));
        (await test.Verify(session, test.Sender.Code())).Should().BeTrue();
        test.Clock.Advance(TimeSpan.FromMinutes(5));
        var complete = () => test.Complete(session, "expired");
        await complete.Should().ThrowAsync<InvalidInputException>();
        await test.Run(async service => await ((RegistrationService)service).CleanupAsync());
        await using var db = CreateAppDbContext();
        (await db.PendingRegistrations.CountAsync()).Should().Be(0);
        (await db.Users.AnyAsync(x => x.Email == "expiry@example.test")).Should().BeFalse();
    }

    [Fact]
    public async Task PasswordValidationFailure_PreservesVerifiedSessionForCorrection()
    {
        await using var test = new Harness(ConnectionString);
        var session = await test.Start("password@example.test");
        (await test.Verify(session, test.Sender.Code())).Should().BeTrue();
        var invalid = () => test.Complete(session, "password", "weak");
        await invalid.Should().ThrowAsync<IdentityOperationException>();
        await using (var db = CreateAppDbContext()) {
            (await db.Users.AnyAsync(x => x.Email == "password@example.test")).Should().BeFalse();
            (await db.PendingRegistrations.SingleAsync()).OtpHash.Should().BeNull();
        }
        await test.Complete(session, "password");
    }

    [Fact]
    public async Task FailureAfterUserCreation_RollsBackAccountAndPreservesPendingSession()
    {
        await using var test = new Harness(ConnectionString, configure: services => {
            services.Replace(ServiceDescriptor.Scoped<IAuthService>(provider => {
                var real = ActivatorUtilities.CreateInstance<AuthService>(provider);
                return new FailingCreationService(real);
            }));
        });
        var session = await test.Start("rollback@example.test");
        (await test.Verify(session, test.Sender.Code())).Should().BeTrue();
        var complete = () => test.Complete(session, "rollback");
        await complete.Should().ThrowAsync<InvalidInputException>();
        await using var db = CreateAppDbContext();
        (await db.Users.AnyAsync(x => x.Email == "rollback@example.test")).Should().BeFalse();
        (await db.AccountActivities.CountAsync()).Should().Be(0);
        (await db.PendingRegistrations.SingleAsync()).OtpHash.Should().BeNull();
    }

    [Fact]
    public async Task DeliveryFailure_RollsBackStartAndResend_WithoutLeakingProviderDetails()
    {
        await using var test = new Harness(ConnectionString);
        test.Sender.Fail = true;
        var failed = await test.Start("delivery@example.test");
        await using (var db = CreateAppDbContext()) {
            (await db.PendingRegistrations.CountAsync()).Should().Be(0);
        }
        test.Sender.Fail = false;
        var session = await test.Start("delivery@example.test");
        test.Clock.Advance(TimeSpan.FromMinutes(3));
        test.Sender.Fail = true;
        var failedResend = () => test.Resend(session);
        await failedResend.Should().ThrowAsync<InvalidInputException>()
            .WithMessage("We couldn't send a new code. Please try again shortly.");
        await using (var db = CreateAppDbContext()) {
            (await db.PendingRegistrations.SingleAsync()).Resends.Should().Be(0);
        }
        test.Sender.Fail = false;
        (await test.Resend(session)).Should().NotBeNull();
        (await test.Verify(failed, test.Sender.Code())).Should().BeFalse();
    }

    [Fact]
    public async Task Resend_ExplainsTheEmailDeliveryLimit_WithoutSendingAnotherCode()
    {
        await using var test = new Harness(ConnectionString, new() { ["Registration:MaxEmailsPerHour"] = "1" });
        var session = await test.Start("resend-limit@example.test");
        test.Clock.Advance(TimeSpan.FromMinutes(3));

        var resend = () => test.Resend(session);

        await resend.Should().ThrowAsync<InvalidInputException>()
            .WithMessage("Too many codes have been requested for this email. Please try again later.");
        test.Sender.Messages.Should().HaveCount(1);
        await using var db = CreateAppDbContext();
        (await db.PendingRegistrations.SingleAsync()).Resends.Should().Be(0);
    }

    [Fact]
    public async Task EmailThrottlingAndPendingCapacity_ReturnGenericSessions_WithoutExtraEmails()
    {
        await using var test = new Harness(ConnectionString, new() {
            ["Registration:MaxPendingPerEmail"] = "1", ["Registration:MaxPendingRegistrations"] = "2"
        });
        var first = await test.Start("capacity@example.test");
        await test.Start("CAPACITY@example.test");
        await test.Start("other@example.test");
        await test.Start("full@example.test");
        test.Sender.Messages.Should().HaveCount(2);
        (await test.Verify(first, test.Sender.Code(0))).Should().BeTrue();
        await test.Complete(first, "capacity");
        await test.Start("capacity@example.test");
        test.Sender.Messages.Should().HaveCount(2);
        await using var db = CreateAppDbContext();
        (await db.PendingRegistrations.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task RegistrationEndpoints_RejectMissingOrForeignOrigin_AndApplyGlobalLimit()
    {
        await using var test = new Harness(ConnectionString, new() { ["RateLimiting:Auth:RegistrationGlobal:PermitLimit"] = "2" });
        using var client = test.Client();
        client.DefaultRequestHeaders.Remove("Origin");
        using var missing = await client.PostAsJsonAsync("/api/auth/register", new { email = "origin@example.test" });
        missing.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        client.DefaultRequestHeaders.Add("Origin", "https://foreign.example.test");
        using var foreign = await client.PostAsJsonAsync("/api/auth/register", new { email = "origin@example.test" });
        foreign.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var limited = await client.PostAsJsonAsync($"/api/auth/register/{Guid.NewGuid()}/verify", new { otp = "123456" });
        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter.Should().NotBeNull();
        test.Sender.Messages.Should().BeEmpty();
    }

    [Fact]
    public async Task EmailThrottle_SurvivesPendingCleanup_AndRecoversAfterItsWindow()
    {
        await using var test = new Harness(ConnectionString, new() {
            ["Registration:MaxOtpResends"] = "0", ["Registration:MaxEmailsPerHour"] = "1"
        });
        await test.Start("throttle@example.test");
        await test.Start("THROTTLE@example.test");
        test.Sender.Messages.Should().HaveCount(1);
        test.Clock.Advance(TimeSpan.FromMinutes(3));
        await test.Run(service => ((RegistrationService)service).CleanupAsync());
        await test.Start("throttle@example.test");
        test.Sender.Messages.Should().HaveCount(1);
        test.Clock.Advance(TimeSpan.FromHours(1));
        await test.Start("throttle@example.test");
        test.Sender.Messages.Should().HaveCount(2);
    }

    [Fact]
    public async Task ConcurrentStarts_CannotBypassGlobalCapacityOrEmailCooldown()
    {
        await using var test = new Harness(ConnectionString, new() { ["Registration:MaxPendingRegistrations"] = "2" });
        var sessions = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => test.Start("parallel@example.test")));
        sessions.Select(x => x.Status.RegistrationId).Distinct().Should().HaveCount(6);
        test.Sender.Messages.Should().HaveCount(1);
        await Task.WhenAll(Enumerable.Range(0, 6).Select(i => test.Start($"capacity-{i}@example.test")));
        test.Sender.Messages.Should().HaveCount(2);
        await using var db = CreateAppDbContext();
        (await db.PendingRegistrations.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Cleanup_PreservesConfiguredEmailCooldownLongerThanAnHour()
    {
        await using var test = new Harness(ConnectionString, new() {
            ["Registration:MaxOtpResends"] = "0", ["Registration:EmailCooldownSeconds"] = "7200"
        });
        await test.Start("cooldown@example.test");
        test.Clock.Advance(TimeSpan.FromMinutes(61));
        await test.Run(service => ((RegistrationService)service).CleanupAsync());
        await test.Start("cooldown@example.test");
        test.Sender.Messages.Should().HaveCount(1);
        test.Clock.Advance(TimeSpan.FromHours(1));
        await test.Start("cooldown@example.test");
        test.Sender.Messages.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("start", true)]
    [InlineData("start", false)]
    [InlineData("resend", true)]
    [InlineData("resend", false)]
    [InlineData("complete", true)]
    [InlineData("complete", false)]
    [InlineData("verify", true)]
    [InlineData("verify", false)]
    public async Task CommitRetry_DoesNotDuplicateEmailOrAccounts(string operation, bool committed)
    {
        var failure = new CommitFailure(committed);
        await using var test = new Harness(ConnectionString, configure: services =>
            services.AddDbContext<AppDbContext>(builder => builder.AddInterceptors(failure)));
        _ = test.Factory.Services; // Finish role/admin seeding before injecting the fault.
        RegistrationStartResult session;
        if (operation == "start") {
            failure.Armed = true;
            session = await test.Start("retry@example.test");
        } else {
            session = await test.Start("retry@example.test");
            if (operation == "resend") {
                test.Clock.Advance(TimeSpan.FromMinutes(3));
                failure.Armed = true;
                if (committed) {
                    (await test.Resend(session)).Should().NotBeNull();
                } else {
                    var resend = () => test.Resend(session);
                    await resend.Should().ThrowAsync<InvalidInputException>()
                        .WithMessage("We couldn't send a new code. Please try again shortly.");
                }
            } else if (operation == "verify") {
                failure.Armed = true;
                (await test.Verify(session, test.Sender.Code())).Should().BeTrue();
                (await test.Verify(session, test.Sender.Code())).Should().BeFalse();
            } else {
                (await test.Verify(session, test.Sender.Code())).Should().BeTrue();
                failure.Armed = true;
                await test.Complete(session, "retry");
            }
        }
        failure.Injected.Should().BeTrue();
        test.Sender.Messages.Should().HaveCount(operation == "resend" ? 2 : 1);
        await using var db = CreateAppDbContext();
        (await db.Users.CountAsync(x => x.Email == "retry@example.test")).Should().Be(operation == "complete" ? 1 : 0);
        (await db.AccountActivities.CountAsync()).Should().Be(operation == "complete" ? 1 : 0);
        if (operation == "start")
            (await db.PendingRegistrations.AnyAsync(x => x.Id == session.Status.RegistrationId)).Should().Be(committed);
        if (operation == "complete")
            (await db.PendingRegistrations.CountAsync()).Should().Be(0);
        if (operation == "verify")
            (await db.PendingRegistrations.SingleAsync()).OtpHash.Should().BeNull();
    }

    [Fact]
    public async Task OtpEndpoints_ApplySharedIpLimit()
    {
        await using var test = new Harness(ConnectionString, new() { ["RateLimiting:Auth:RegistrationOperations:PermitLimit"] = "1" });
        using var client = test.Client();
        using var first = await client.PostAsJsonAsync($"/api/auth/register/{Guid.NewGuid()}/verify", new { otp = "123456" });
        first.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var second = await client.PostAsync($"/api/auth/register/{Guid.NewGuid()}/resend", null);
        second.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 5)]
    [InlineData(false, 5)]
    public async Task VerificationCommitRetry_CountsEachFailedRequestOnce(bool committed, int attemptNumber)
    {
        var failure = new CommitFailure(committed);
        await using var test = new Harness(ConnectionString, configure: services =>
            services.AddDbContext<AppDbContext>(builder => builder.AddInterceptors(failure)));
        var session = await test.Start("verification-retry@example.test");
        var wrongCode = test.Sender.Code() == "000000" ? "000001" : "000000";
        for (var attempt = 1; attempt < attemptNumber; attempt++)
            (await test.Verify(session, wrongCode)).Should().BeFalse();

        failure.Armed = true;
        (await test.Verify(session, wrongCode)).Should().BeFalse();
        failure.Injected.Should().BeTrue();
        await using var db = CreateAppDbContext();
        var pending = await db.PendingRegistrations.SingleOrDefaultAsync();
        if (attemptNumber == 5)
            pending.Should().BeNull();
        else
            pending!.FailedAttempts.Should().Be(attemptNumber);
    }

    [Fact]
    public async Task ThrottleCleanup_CannotAbortAConcurrentNewRegistration()
    {
        var reservation = new PauseThrottleReservation();
        await using var test = new Harness(ConnectionString, configure: services =>
            services.AddDbContext<AppDbContext>(builder => builder.AddInterceptors(reservation)));
        await test.Start("cleanup-race@example.test");
        test.Clock.Advance(TimeSpan.FromMinutes(61));
        reservation.Armed = true;
        var start = test.Start("cleanup-race@example.test");
        Task<int>? cleanup = null;
        try {
            await reservation.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            cleanup = test.Run(service => ((RegistrationService)service).CleanupAsync());
            await reservation.CleanupLockRequested.Task.WaitAsync(TimeSpan.FromSeconds(10));
            cleanup.IsCompleted.Should().BeFalse();
        } finally {
            reservation.Release.TrySetResult();
        }

        var session = await start.WaitAsync(TimeSpan.FromSeconds(10));
        await cleanup!.WaitAsync(TimeSpan.FromSeconds(10));
        test.Sender.Messages.Should().HaveCount(2);
        await using var db = CreateAppDbContext();
        (await db.PendingRegistrations.SingleAsync()).Id.Should().Be(session.Status.RegistrationId);
        (await db.RegistrationEmailThrottles.SingleAsync()).SentCount.Should().Be(1);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public async Task VerificationCommitRecovery_CountsBothRequestsOnceWhenAnotherFailureCommits(bool committed, int initialFailures)
    {
        var failure = new CommitFailure(committed);
        await using var test = new Harness(ConnectionString, configure: services =>
            services.AddDbContext<AppDbContext>(builder => builder.AddInterceptors(failure)));
        var session = await test.Start("competing-verification@example.test");
        var wrongCode = test.Sender.Code() == "000000" ? "000001" : "000000";
        for (var attempt = 0; attempt < initialFailures; attempt++)
            (await test.Verify(session, wrongCode)).Should().BeFalse();
        failure.CompetingWrite = async () => (await test.Verify(session, wrongCode)).Should().BeFalse();
        failure.Armed = true;

        (await test.Verify(session, wrongCode)).Should().BeFalse();

        failure.Injected.Should().BeTrue();
        await using var db = CreateAppDbContext();
        var pending = await db.PendingRegistrations.SingleOrDefaultAsync();
        if (initialFailures == 3)
            pending.Should().BeNull();
        else
            pending!.FailedAttempts.Should().Be(2);
    }

    [Fact]
    public async Task VerificationCommitRecovery_DoesNotRepeatAFailedRequestAfterConcurrentResend()
    {
        var failure = new CommitFailure(true);
        await using var test = new Harness(ConnectionString, configure: services =>
            services.AddDbContext<AppDbContext>(builder => builder.AddInterceptors(failure)));
        var session = await test.Start("verification-resend-race@example.test");
        var wrongCode = test.Sender.Code() == "000000" ? "000001" : "000000";
        test.Clock.Advance(TimeSpan.FromMinutes(3) - TimeSpan.FromSeconds(1));
        failure.CompetingWrite = async () => {
            test.Clock.Advance(TimeSpan.FromSeconds(2));
            (await test.Resend(session)).Should().NotBeNull();
        };
        failure.Armed = true;

        (await test.Verify(session, wrongCode)).Should().BeFalse();

        failure.Injected.Should().BeTrue();
        await using var db = CreateAppDbContext();
        var pending = await db.PendingRegistrations.SingleAsync();
        pending.FailedAttempts.Should().Be(1);
        pending.Resends.Should().Be(1);
    }

    [Theory]
    [InlineData("verify")]
    [InlineData("resend")]
    public async Task PendingCleanup_WaitsForActiveRequest_AndPreservesItsExtendedDeadline(string operation)
    {
        var pendingUpdate = new PausePendingUpdate();
        var maxResends = operation == "verify" ? "0" : "2";
        await using var test = new Harness(ConnectionString,
            new() { ["Registration:MaxOtpResends"] = maxResends },
            services => services.AddDbContext<AppDbContext>(builder => builder.AddInterceptors(pendingUpdate)));
        var session = await test.Start("pending-cleanup-race@example.test");
        var lifetime = session.Status.ExpiresAt - test.Clock.GetUtcNow();
        test.Clock.Advance(lifetime - TimeSpan.FromSeconds(1));
        pendingUpdate.Armed = true;
        Task<bool> request;
        if (operation == "verify")
            request = test.Verify(session, test.Sender.Code());
        else
            request = test.Run(async service => await ((RegistrationService)service).DeliverResendAsync(session.Status.RegistrationId, session.SessionSecret) is not null);

        Task<int>? cleanup = null;
        try {
            await pendingUpdate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            test.Clock.Advance(TimeSpan.FromSeconds(2));
            cleanup = test.Run(service => ((RegistrationService)service).CleanupAsync());
            await pendingUpdate.CleanupLockRequested.Task.WaitAsync(TimeSpan.FromSeconds(10));
            cleanup.IsCompleted.Should().BeFalse();
        } finally {
            pendingUpdate.Release.TrySetResult();
        }

        (await request.WaitAsync(TimeSpan.FromSeconds(10))).Should().BeTrue();
        (await cleanup!.WaitAsync(TimeSpan.FromSeconds(10))).Should().Be(0);
        await using var db = CreateAppDbContext();
        var pending = await db.PendingRegistrations.SingleAsync();
        pending.ExpiresAt.Should().BeAfter(test.Clock.GetUtcNow());
        if (operation == "verify")
            pending.OtpHash.Should().BeNull();
        else
            pending.Resends.Should().Be(1);
    }

    [Fact]
    public async Task PublicStarts_ForExistingAndNewAddresses_RespondWhileSmtpIsBlocked()
    {
        await using var test = new Harness(ConnectionString, automaticDelivery: true);
        test.Sender.Block = true;
        using var client = test.Client();
        try {
            await PostJsonAsync<RegistrationStatus>(client, "/api/auth/register", new { email = "blocked@example.test" })
                .WaitAsync(TimeSpan.FromSeconds(10));
            await test.Sender.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var existing = await PostJsonAsync<RegistrationStatus>(client, "/api/auth/register", new { email = "admin@local.test" })
                .WaitAsync(TimeSpan.FromSeconds(5));
            var unknown = await PostJsonAsync<RegistrationStatus>(client, "/api/auth/register", new { email = "other@example.test" })
                .WaitAsync(TimeSpan.FromSeconds(5));
            existing.RegistrationId.Should().NotBeEmpty();
            unknown.RegistrationId.Should().NotBeEmpty();
            test.Sender.Release.Task.IsCompleted.Should().BeFalse();
        } finally {
            test.Sender.Release.TrySetResult();
        }
    }

    [Theory]
    [InlineData("existing")]
    [InlineData("cooldown")]
    [InlineData("per-email-capacity")]
    [InlineData("global-capacity")]
    [InlineData("delivery-failure")]
    [InlineData("queue-full")]
    public async Task PublicResends_DoNotDistinguishRejectedStarts_FromRealAttempts(string rejection)
    {
        var overrides = new Dictionary<string, string?>();
        if (rejection == "per-email-capacity")
            overrides["Registration:MaxPendingPerEmail"] = "1";
        if (rejection == "global-capacity")
            overrides["Registration:MaxPendingRegistrations"] = "1";
        if (rejection == "queue-full")
            overrides["Registration:QueueCapacity"] = "1";
        await using var test = new Harness(ConnectionString, overrides);
        using var realClient = test.Client();
        using var rejectedClient = test.Client();
        var real = await PostJsonAsync<RegistrationStatus>(realClient, "/api/auth/register", new { email = "real@example.test" });
        if (rejection != "queue-full")
            await test.DeliverNextAsync();
        if (rejection == "per-email-capacity")
            test.Clock.Advance(TimeSpan.FromSeconds(31));
        if (rejection == "delivery-failure")
            test.Sender.Fail = true;
        var rejectedEmail = rejection == "existing" ? "admin@local.test" : "rejected@example.test";
        if (rejection is "cooldown" or "per-email-capacity")
            rejectedEmail = "real@example.test";
        var rejected = await PostJsonAsync<RegistrationStatus>(rejectedClient, "/api/auth/register", new { email = rejectedEmail });
        await test.DeliverNextAsync();
        test.Sender.Fail = false;
        await using (var db = CreateAppDbContext()) {
            (await db.PendingRegistrations.AnyAsync(registration => registration.Id == rejected.RegistrationId)).Should().BeFalse();
        }

        // Compare before expiry, after expiry, after both resends, and after terminal expiry.
        for (var attempt = 0; attempt < 4; attempt++) {
            if (attempt > 0)
                test.Clock.Advance(TimeSpan.FromMinutes(3));
            var realResponse = await PostJsonAsync<RegistrationStatus>(realClient, $"/api/auth/register/{real.RegistrationId}/resend", new { });
            await test.DeliverNextAsync();
            var rejectedResponse = await PostJsonAsync<RegistrationStatus>(rejectedClient, $"/api/auth/register/{rejected.RegistrationId}/resend", new { });
            await test.DeliverNextAsync();
            (rejectedResponse with { RegistrationId = Guid.Empty }).Should().Be(realResponse with { RegistrationId = Guid.Empty });
            test.Sender.Messages.Should().OnlyContain(message => message.Recipient == "real@example.test");
        }
        test.Sender.Messages.Should().HaveCount(3);
    }

    [Fact]
    public async Task PublicResends_RespondWithoutWaitingForSmtp_AndCannotSendWithAnotherAttemptsSecret()
    {
        await using var test = new Harness(ConnectionString);
        var session = await test.Start("resend-blocked@example.test");
        var other = await test.Start("other-secret@example.test");
        test.Clock.Advance(TimeSpan.FromMinutes(3));
        test.Sender.Block = true;
        var result = await test.Run(service => service.ResendAsync(session.Status.RegistrationId, session.SessionSecret));
        result.Should().NotBeNull();
        var delivery = test.DeliverNextAsync();
        await test.Sender.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try {
            var wrongSecret = await test.Run(service => service.ResendAsync(session.Status.RegistrationId, other.SessionSecret))
                .WaitAsync(TimeSpan.FromSeconds(5));
            (wrongSecret with { RegistrationId = Guid.Empty }).Should().Be(result with { RegistrationId = Guid.Empty });
            test.Sender.Release.Task.IsCompleted.Should().BeFalse();
        } finally {
            test.Sender.Release.TrySetResult();
            await delivery;
        }
        await test.DeliverNextAsync();
        test.Sender.Messages.Should().HaveCount(3);
    }

    [Fact]
    public async Task PublicResends_WithAFullQueue_ReturnTheSameResponseWithoutAnotherDelivery()
    {
        await using var test = new Harness(ConnectionString, new() { ["Registration:QueueCapacity"] = "1" });
        var session = await test.Start("resend-queue@example.test");
        test.Clock.Advance(TimeSpan.FromMinutes(3));

        var queued = await test.Run(service => service.ResendAsync(session.Status.RegistrationId, session.SessionSecret));
        var dropped = await test.Run(service => service.ResendAsync(session.Status.RegistrationId, session.SessionSecret));

        dropped.Should().Be(queued);
        await test.DeliverNextAsync();
        test.Sender.Messages.Should().HaveCount(2);
        await using var db = CreateAppDbContext();
        (await db.PendingRegistrations.SingleAsync()).Resends.Should().Be(1);
    }

    [Fact]
    public async Task QueuedResend_PastItsOtpDeadline_DoesNotSendOrConsumeAResend()
    {
        await using var test = new Harness(ConnectionString);
        var session = await test.Start("resend-expired-queue@example.test");
        test.Clock.Advance(TimeSpan.FromMinutes(3));
        await test.Run(service => service.ResendAsync(session.Status.RegistrationId, session.SessionSecret));
        test.Clock.Advance(TimeSpan.FromMinutes(3));

        await test.DeliverNextAsync();

        test.Sender.Messages.Should().HaveCount(1);
        await using var db = CreateAppDbContext();
        (await db.PendingRegistrations.SingleAsync()).Resends.Should().Be(0);
    }

    [Fact]
    public async Task FullQueue_ReturnsGenericSessionWithoutCreatingAnExtraAttempt()
    {
        await using var test = new Harness(ConnectionString, new() { ["Registration:QueueCapacity"] = "1" });
        var first = await test.Run(service => service.StartAsync("queued@example.test"));
        var overflow = await test.Run(service => service.StartAsync("overflow@example.test"));
        overflow.Status.RegistrationId.Should().NotBe(first.Status.RegistrationId);
        test.Sender.Messages.Should().BeEmpty();

        await test.DeliverNextAsync();

        test.Sender.Messages.Should().HaveCount(1);
        await using var db = CreateAppDbContext();
        (await db.PendingRegistrations.SingleAsync()).Id.Should().Be(first.Status.RegistrationId);
    }

    [Fact]
    public async Task QueuedStart_PastItsOtpDeadline_IsDiscardedWithoutSendingAnExpiredCode()
    {
        await using var test = new Harness(ConnectionString);
        await test.Run(service => service.StartAsync("abandoned-queue@example.test"));
        test.Clock.Advance(TimeSpan.FromMinutes(3));

        await test.DeliverNextAsync();

        test.Sender.Messages.Should().BeEmpty();
        await using var db = CreateAppDbContext();
        (await db.PendingRegistrations.CountAsync()).Should().Be(0);
        (await db.RegistrationEmailThrottles.CountAsync()).Should().Be(0);
    }

    private sealed class PauseThrottleReservation : DbCommandInterceptor
    {
        public bool Armed { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CleanupLockRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Entered.Task.IsCompleted && command.CommandText.Contains("pg_advisory_xact_lock"))
                CleanupLockRequested.TrySetResult();
            return ValueTask.FromResult(result);
        }

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command,
            CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            // Pause delivery after loading the stale throttle, while it still holds the email lock.
            if (Armed && command.CommandText.Contains("FROM \"RegistrationEmailThrottles\""))
                await PauseAsync(cancellationToken);
            return result;
        }

        private async Task PauseAsync(CancellationToken ct)
        {
            Armed = false;
            Entered.TrySetResult();
            await Release.Task.WaitAsync(ct);
        }
    }

    private sealed class PausePendingUpdate : DbCommandInterceptor
    {
        public bool Armed { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CleanupLockRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Entered.Task.IsCompleted && command.CommandText.Contains("pg_advisory_xact_lock"))
                CleanupLockRequested.TrySetResult();
            return ValueTask.FromResult(result);
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (Armed && command.CommandText.Contains("UPDATE \"PendingRegistrations\"")) {
                Armed = false;
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    private sealed class CommitFailure : DbTransactionInterceptor
    {
        private readonly bool _committed;

        public CommitFailure(bool committed)
        {
            _committed = committed;
        }

        public bool Armed { get; set; }
        public bool Injected { get; private set; }
        public Func<Task>? CompetingWrite { get; set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Armed && !Injected && !_committed) {
                Injected = true;
                await transaction.RollbackAsync(cancellationToken);
                if (CompetingWrite is not null)
                    await CompetingWrite();
                throw new NpgsqlException("Simulated failed commit.", new IOException());
            }
            return result;
        }

        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Armed && !Injected && _committed) {
                Injected = true;
                if (CompetingWrite is not null)
                    await CompetingWrite();
                throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
            }
        }
    }

    private sealed class FailingCreationService : IAuthService
    {
        private readonly IAuthService _real;

        public FailingCreationService(IAuthService real)
        {
            _real = real;
        }

        public async Task<string> CreateUserWithDefaultRoleAsync(RegisterRequest request)
        {
            await _real.CreateUserWithDefaultRoleAsync(request);
            throw new InvalidInputException("Simulated failure after account creation.");
        }
        public Task<LoginUserInfo> VerifyLoginCredentialsAsync(LoginRequest request) => _real.VerifyLoginCredentialsAsync(request);
        public Task<bool> UsernameExistAsync(string username) => _real.UsernameExistAsync(username);
        public Task<bool> EmailExistAsync(string email) => _real.EmailExistAsync(email);
        public Task<bool> RegisteredUserMatchesAsync(string id, string email, string username) => _real.RegisteredUserMatchesAsync(id, email, username);
    }
    private sealed class Harness : IAsyncDisposable
    {
        private readonly KanbanApiFactory _base;
        private readonly SemaphoreSlim _deliveryLock = new(1, 1);
        public WebApplicationFactory<Program> Factory { get; }
        public TestClock Clock { get; } = new();
        public RecordingSender Sender { get; } = new();

        public Harness(string connection, Dictionary<string, string?>? overrides = null,
            Action<IServiceCollection>? configure = null, bool automaticDelivery = false)
        {
            _base = new KanbanApiFactory(connection, configurationOverrides: overrides);
            Factory = _base.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => {
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Clock));
                services.Replace(ServiceDescriptor.Singleton<IEmailSender>(Sender));
                if (!automaticDelivery) {
                    var registrationWorker = services.Single(descriptor =>
                        descriptor.ServiceType == typeof(IHostedService) &&
                        descriptor.ImplementationType == typeof(RegistrationDeliveryHostedService));
                    services.Remove(registrationWorker);
                }
                configure?.Invoke(services);
            }));
        }
        public HttpClient Client()
        {
            var client = Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
            client.DefaultRequestHeaders.Add("Origin", "http://localhost:5173");
            return client;
        }
        public async Task<T> Run<T>(Func<IRegistrationService, Task<T>> operation)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            return await operation(scope.ServiceProvider.GetRequiredService<IRegistrationService>());
        }
        public async Task<RegistrationStartResult> Start(string email)
        {
            var result = await Run(service => new StartRegistrationHandler(service).HandleAsync(new StartRegistrationRequest(email)));
            await DeliverNextAsync();
            return result;
        }
        public async Task DeliverNextAsync()
        {
            await _deliveryLock.WaitAsync();
            try {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var queue = Factory.Services.GetRequiredService<RegistrationQueue>();
                await using var requests = queue.ReadAllAsync(deadline.Token).GetAsyncEnumerator(deadline.Token);
                (await requests.MoveNextAsync()).Should().BeTrue();
                await Run(async service => {
                    await ((RegistrationService)service).DeliverAsync(requests.Current, deadline.Token);
                    return true;
                });
            } finally {
                _deliveryLock.Release();
            }
        }
        public Task<bool> Verify(RegistrationStartResult session, string code) => Run(service => new VerifyRegistrationHandler(service).HandleAsync(session.Status.RegistrationId, session.SessionSecret, new VerifyRegistrationRequest(code)));
        public Task<RegistrationStatus?> Resend(RegistrationStartResult session) => Run(service => ((RegistrationService)service).DeliverResendAsync(session.Status.RegistrationId, session.SessionSecret));
        public Task Complete(RegistrationStartResult session, string username, string password = Password) => Run(async service => {
            await new CompleteRegistrationHandler(service).HandleAsync(session.Status.RegistrationId, session.SessionSecret, new(username, password));
            return true;
        });
        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            await _base.DisposeAsync();
            _deliveryLock.Dispose();
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan duration) => _now += duration;
    }
    private sealed class RecordingSender : IEmailSender
    {
        public ConcurrentQueue<EmailMessage> Messages { get; } = new();
        public bool Fail { get; set; }
        public bool Block { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Code(int index = -1) => Regex.Match(index < 0 ? Messages.Last().Body : Messages.ElementAt(index).Body, @"\b\d{6}\b").Value;
        public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (Fail) throw new InvalidOperationException("SMTP password secret code " + message.Body);
            Messages.Enqueue(message);
            if (Block) {
                Started.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
        }
    }
}
