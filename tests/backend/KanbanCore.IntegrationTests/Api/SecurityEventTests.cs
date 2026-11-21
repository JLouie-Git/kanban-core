using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Projects.Transfer;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.WebUtilities;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class SecurityEventTests : ApiEndpointTestBase
{
    public SecurityEventTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task VerificationAndRecovery_AllLoggingCategoriesExcludeSecrets_IncludingProviderFailures()
    {
        const string providerUsername = "private-smtp-username";
        const string providerPassword = "private-smtp-password";
        const string resetPassword = "Private-recovery123!";
        const string currentPassword = "Private-current123!";
        var sender = new FailingEmailSender(providerUsername, providerPassword);
        using var logs = new AllCategoryLogs();
        await using var baseFactory = new KanbanApiFactory(ConnectionString,
            configurationOverrides: new Dictionary<string, string?> {
                ["Logging:LogLevel:Default"] = "Trace",
                ["Logging:LogLevel:Microsoft.AspNetCore"] = "Trace",
                ["Authentication:Email:Smtp:Username"] = providerUsername,
                ["Authentication:Email:Smtp:Password"] = providerPassword
            });
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => {
            services.AddSingleton<ILoggerProvider>(logs);
            services.Replace(ServiceDescriptor.Singleton<IEmailSender>(sender));
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        var user = await RegisterAsync(client);
        Authenticate(client, user.Token);
        var login = await LoginAsync(client, user.Email, Password);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<KanbanCore.Infrastructure.Identity.ApplicationUser>>();
        var securityStamp = (await users.FindByIdAsync(user.UserId))!.SecurityStamp!;
        var refreshToken = await scope.ServiceProvider.GetRequiredService<IRefreshTokenService>().CreateAsync(user.UserId);
        var cookie = $"{KanbanCore.Api.Auth.RefreshTokenCookie.Name}={refreshToken}";
        var authorization = $"Bearer {user.Token}";
        client.DefaultRequestHeaders.Add("Cookie", cookie);

        using var passwordChange = await client.PostAsJsonAsync("/api/me/change-password",
            new ChangeMyPasswordRequest(currentPassword, resetPassword));
        passwordChange.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var emailChange = await client.PostAsJsonAsync("/api/me/change-email",
            new KanbanCore.Application.Features.Me.ChangeEmail.ChangeMyEmailRequest(
                "changed@example.test", currentPassword, "private-concurrency-stamp"));
        emailChange.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var verification = await client.PostAsync("/api/me/email-verification", null);
        verification.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var verificationMessage = sender.Messages.Single();
        var verificationToken = ReadEmailToken(verificationMessage);
        using var confirmation = await client.PostAsJsonAsync("/api/auth/confirm-email",
            new { userId = user.UserId, token = verificationToken });
        confirmation.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var invalidConfirmation = await client.PostAsJsonAsync("/api/auth/confirm-email",
            new { userId = user.UserId, token = "private-invalid-verification-token" });
        invalidConfirmation.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var recovery = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = user.Email });
        recovery.StatusCode.Should().Be(HttpStatusCode.OK);
        await logs.RecoveryDeliveryFailed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var recoveryMessage = sender.Messages.Last();
        var recoveryToken = ReadEmailToken(recoveryMessage);
        using var invalidReset = await client.PostAsJsonAsync("/api/auth/reset-password",
            new { userId = user.UserId, token = "private-invalid-reset-token", newPassword = resetPassword });
        invalidReset.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var reset = await client.PostAsJsonAsync("/api/auth/reset-password",
            new { userId = user.UserId, token = recoveryToken, newPassword = resetPassword });
        reset.StatusCode.Should().Be(HttpStatusCode.NoContent);

        logs.AssertNoSecrets(Password, currentPassword, resetPassword, user.Token, login.Token, refreshToken, cookie, authorization,
            providerUsername, providerPassword, verificationToken, recoveryToken,
            verificationMessage.Body, recoveryMessage.Body, "private-invalid-verification-token", "private-invalid-reset-token",
            "private-concurrency-stamp", securityStamp);
        logs.Categories.Should().Contain(SecurityEventLogger.CategoryName)
            .And.Contain(typeof(EmailVerificationService).FullName!)
            .And.Contain(typeof(PasswordRecoveryService).FullName!);
        logs.Categories.Should().Contain(category => category.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("message")]
    [InlineData("state")]
    [InlineData("state-array")]
    [InlineData("scope")]
    [InlineData("exception")]
    public void AllCategoryCapture_DetectsSecretsInEveryLoggingSurface(string surface)
    {
        const string secret = "synthetic-log-secret";
        using var logs = new AllCategoryLogs();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(logs));
        var logger = factory.CreateLogger("NonSecurityCategory");
        using var scope = logger.BeginScope(new Dictionary<string, object?> {
            ["Context"] = surface == "scope" ? secret : "safe-context"
        });
        var state = new Dictionary<string, object?> {
            ["Value"] = surface == "state" ? secret : surface == "state-array" ? new[] { secret } : (object)"safe-value"
        };
        var exception = surface == "exception" ? new InvalidOperationException(secret) : null;
        logger.Log(LogLevel.Information, new EventId(1), state, exception,
            (_, _) => surface == "message" ? secret : "Safe message");

        FluentActions.Invoking(() => logs.AssertNoSecrets(secret)).Should().Throw<Exception>();
    }

    private static string ReadEmailToken(EmailMessage message)
    {
        var link = new Uri(message.Body.Split('\n')[1]);
        return QueryHelpers.ParseQuery(link.Fragment[1..])["token"].ToString();
    }

    private sealed class FailingEmailSender : IEmailSender
    {
        private readonly string _username;
        private readonly string _password;

        public FailingEmailSender(string username, string password)
        {
            _username = username;
            _password = password;
        }

        public ConcurrentQueue<EmailMessage> Messages { get; } = new();

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            Messages.Enqueue(message);
            throw new InvalidOperationException($"SMTP failed: {_username} {_password} {message.Body}");
        }
    }

    private sealed class AllCategoryLogs : ILoggerProvider, ISupportExternalScope
    {
        private readonly ConcurrentQueue<(string Category, string Text)> _entries = new();
        private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();
        public TaskCompletionSource RecoveryDeliveryFailed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IEnumerable<string> Categories => _entries.Select(entry => entry.Category).Distinct();
        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;
        public ILogger CreateLogger(string categoryName) => new CaptureLogger(this, categoryName);
        public void Dispose() { }

        public void AssertNoSecrets(params string[] secrets)
        {
            _entries.Should().NotBeEmpty();
            foreach (var entry in _entries)
                foreach (var secret in secrets) {
                    // Report the category without echoing the secret into test output.
                    entry.Text.Contains(secret, StringComparison.Ordinal).Should().BeFalse(
                        "category {0} must exclude secrets", entry.Category);
                    entry.Text.Contains(Uri.EscapeDataString(secret), StringComparison.Ordinal).Should().BeFalse(
                        "category {0} must exclude encoded secrets", entry.Category);
                }
        }

        private static string FormatState(object? state) => state switch {
            string text => text,
            IEnumerable<KeyValuePair<string, object?>> fields =>
                string.Join("|", fields.Select(field => $"{field.Key}={FormatState(field.Value)}")),
            System.Collections.IEnumerable values => string.Join("|", values.Cast<object?>().Select(FormatState)),
            _ => state?.ToString() ?? string.Empty
        };

        private sealed class CaptureLogger : ILogger
        {
            private readonly AllCategoryLogs _owner;
            private readonly string _category;

            public CaptureLogger(AllCategoryLogs owner, string category)
            {
                _owner = owner;
                _category = category;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => _owner._scopes.Push(state);
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var scopes = new List<string>();
                _owner._scopes.ForEachScope((scope, captured) => captured.Add(FormatState(scope)), scopes);
                var message = formatter(state, exception);
                _owner._entries.Enqueue((_category,
                    $"{eventId.Name}|{message}|{FormatState(state)}|{string.Join("|", scopes)}|{exception}"));
                if (_category == typeof(PasswordRecoveryService).FullName && message == "Password recovery delivery failed.")
                    _owner.RecoveryDeliveryFailed.TrySetResult();
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VerificationAndRecovery_RecordSafeRequestsAndRejections(bool providerFails)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var logs = Capture(factory, providerFails);
        using var client = CreateClient(factory);
        var user = await RegisterAsync(client);
        Authenticate(client, user.Token);
        using var request = await client.PostAsync("/api/me/email-verification", null);
        request.StatusCode.Should().Be(HttpStatusCode.Accepted);
        using var invalid = await client.PostAsJsonAsync("/api/auth/confirm-email",
            new { userId = user.UserId, token = "private-verification-token" });
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var wrongAccount = await client.PostAsJsonAsync("/api/auth/confirm-email",
            new { userId = "private-submitted-id", token = "private-verification-token" });
        wrongAccount.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var recovery = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = user.Email });
        recovery.StatusCode.Should().Be(HttpStatusCode.OK);
        using var reset = await client.PostAsJsonAsync("/api/auth/reset-password",
            new { userId = user.UserId, token = "private-reset-token", newPassword = "Private-password123!" });
        reset.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        logs.For(SecurityAction.EmailVerificationRequested).Should().ContainSingle();
        logs.For(SecurityAction.EmailVerificationConfirmed).Should().HaveCount(2);
        logs.For(SecurityAction.PasswordRecoveryRequested).Should().ContainSingle();
        logs.For(SecurityAction.PasswordResetRejected).Should().ContainSingle();
        logs.AssertNoSecrets(user.Email, user.Token, "private-submitted-id", "private-verification-token",
            "private-reset-token", "Private-password123!");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedLogins_ShouldRecordEveryRejectionAndOnePersistedLockout_WithoutCredentials(bool providerFails)
    {
        await using var factory = new KanbanApiFactory(ConnectionString,
            configurationOverrides: new Dictionary<string, string?>
            {
                ["Authentication:Lockout:MaxFailedAccessAttempts"] = "2"
            });
        using var logs = Capture(factory, providerFails);
        using var client = CreateClient(factory);
        var user = await RegisterAsync(client);
        client.DefaultRequestHeaders.Add("Origin", "https://localhost");
        const string wrongPassword = "Wrong-secret-password:123!";
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Username, wrongPassword));
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
        using var unknown = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("unknown-private-identifier", wrongPassword));
        unknown.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        logs.For(SecurityAction.AuthenticationFailed).Should().HaveCount(4);
        logs.For(SecurityAction.AuthenticationFailed).Count(e => Equals(e.Fields["UserId"], user.UserId)).Should().Be(3);
        logs.For(SecurityAction.AuthenticationFailed).Last().Fields["UserId"].Should().BeNull();
        var locked = logs.For(SecurityAction.AccountLockedOut).Should().ContainSingle().Subject;
        locked.Fields["FailedAttemptCount"].Should().Be(2);
        locked.Fields["Outcome"].Should().Be("Succeeded");
        using var scope = factory.Services.CreateScope();
        var persisted = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.SingleAsync(u => u.Id == user.UserId);
        // PostgreSQL timestamps have microsecond precision; .NET also stores sub-microsecond ticks.
        ((DateTimeOffset)locked.Fields["LockoutEnd"]!).Should().BeCloseTo(persisted.LockoutEnd!.Value, TimeSpan.FromMicroseconds(1));
        logs.AssertNoSecrets(Password, wrongPassword, user.Token, user.Email, user.Username, "unknown-private-identifier");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Replay_ShouldRecordInternalIdentifiersAndRevokeDescendants_WithoutTokenMaterial(bool providerFails)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var logs = Capture(factory, providerFails);
        using var client = CreateClient(factory);
        var user = await RegisterAsync(client);
        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IRefreshTokenService>();
        var raw = await service.CreateAsync(user.UserId);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var token = db.ChangeTracker.Entries<KanbanCore.Infrastructure.Identity.RefreshToken>().Single().Entity;
        var rotated = await service.RotateAsync(raw);
        using var replayClient = factory.CreateClient(new() { HandleCookies = false, BaseAddress = new Uri("https://localhost") });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("Origin", "http://localhost:5173");
        request.Headers.Add("Cookie", $"{KanbanCore.Api.Auth.RefreshTokenCookie.Name}={raw}");
        request.Headers.Add("Authorization", $"Bearer {user.Token}");
        using var replay = await replayClient.SendAsync(request);
        replay.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var entry = logs.For(SecurityAction.RefreshTokenReplayDetected).Should().ContainSingle().Subject;
        entry.Fields["UserId"].Should().Be(user.UserId);
        entry.Fields["ResourceId"].Should().Be(token.Id);
        entry.Fields["Outcome"].Should().Be("Detected");
        var retry = () => service.RotateAsync(rotated.RefreshToken!);
        await retry.Should().ThrowAsync<UnauthorizedAccessException>();
        logs.AssertNoSecrets(raw, rotated.RefreshToken!, token.TokenHash, token.SecurityStamp!, user.Token,
            $"{KanbanCore.Api.Auth.RefreshTokenCookie.Name}={raw}", $"Bearer {user.Token}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrivilegedChanges_ShouldRecordActorsTargetsAndResults_WithoutRequestSecrets(bool providerFails)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var logs = Capture(factory, providerFails);
        using var ownerClient = CreateClient(factory);
        using var targetClient = CreateClient(factory);
        using var adminClient = CreateClient(factory);
        var owner = await RegisterAsync(ownerClient);
        var target = await RegisterAsync(targetClient);
        Authenticate(ownerClient, owner.Token);
        Authenticate(targetClient, target.Token);
        var admin = await LoginAsync(adminClient, "Administrator", "Admin:12345!");
        Authenticate(adminClient, admin.Token);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var adminId = await db.Users.Where(u => u.UserName == "Administrator").Select(u => u.Id).SingleAsync();

        using var rejectedPassword = await ownerClient.PostAsJsonAsync("/api/me/change-password", new ChangeMyPasswordRequest("wrong-secret", ChangedPassword));
        rejectedPassword.IsSuccessStatusCode.Should().BeFalse();
        logs.For(SecurityAction.PasswordChanged).Should().BeEmpty();
        using var changed = await ownerClient.PostAsJsonAsync("/api/me/change-password", new ChangeMyPasswordRequest(Password, ChangedPassword));
        changed.StatusCode.Should().Be(HttpStatusCode.NoContent);
        logs.AssertEvent(SecurityAction.PasswordChanged, owner.UserId, owner.UserId);

        using var forbidden = await targetClient.DeleteAsync($"/api/admin/users/{owner.UserId}");
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        logs.For(SecurityAction.AccountDeactivated).Should().BeEmpty();
        using var deactivated = await adminClient.DeleteAsync($"/api/admin/users/{target.UserId}");
        deactivated.StatusCode.Should().Be(HttpStatusCode.NoContent);
        logs.AssertEvent(SecurityAction.AccountDeactivated, target.UserId, adminId);
        using var reactivated = await adminClient.PatchAsync($"/api/admin/users/{target.UserId}/reactivate", null);
        reactivated.StatusCode.Should().Be(HttpStatusCode.NoContent);
        logs.AssertEvent(SecurityAction.AccountReactivated, target.UserId, adminId);

        var ownerAuth = await LoginAsync(ownerClient, owner.Username, ChangedPassword);
        Authenticate(ownerClient, ownerAuth.Token);
        var targetAuth = await LoginAsync(targetClient, target.Username, Password);
        Authenticate(targetClient, targetAuth.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(ownerClient, "/api/projects", new CreateProjectRequest("Security events", "Privileged changes"));
        using var transfer = await adminClient.PatchAsync($"/api/admin/projects/{project.Id}/{target.UserId}/ownership", null);
        transfer.StatusCode.Should().Be(HttpStatusCode.NoContent);
        logs.AssertEvent(SecurityAction.AdminProjectOwnershipTransferred, target.UserId, adminId, project.Id);
        using var ownerTransfer = await targetClient.PostAsJsonAsync($"/api/projects/{project.Id}/transfer-owner", new TransferProjectOwnerRequest(owner.UserId));
        ownerTransfer.StatusCode.Should().Be(HttpStatusCode.NoContent);
        logs.AssertEvent(SecurityAction.ProjectOwnershipTransferred, owner.UserId, target.UserId, project.Id);
        var details = await GetJsonAsync<KanbanCore.Application.Features.Projects.GetDetails.GetProjectDetailsResponse>(ownerClient, $"/api/projects/{project.Id}");
        using var deactivateProject = await ownerClient.DeleteAsync($"/api/projects/{project.Id}?version={details.Version}");
        deactivateProject.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var reactivateProject = await adminClient.PatchAsync($"/api/admin/projects/{project.Id}/reactivate", null);
        reactivateProject.StatusCode.Should().Be(HttpStatusCode.NoContent);
        logs.AssertEvent(SecurityAction.AdminProjectReactivated, null, adminId, project.Id);
        using var unchanged = await adminClient.PatchAsync($"/api/admin/projects/{project.Id}/reactivate", null);
        unchanged.StatusCode.Should().Be(HttpStatusCode.NoContent);
        logs.For(SecurityAction.AdminProjectReactivated).Last().Fields["Outcome"].Should().Be("NoChange");
        logs.AssertNoSecrets(Password, ChangedPassword, "wrong-secret", "Admin:12345!", owner.Token, target.Token, admin.Token, ownerAuth.Token, targetAuth.Token);
    }

    private static SecurityLogs Capture(KanbanApiFactory factory, bool providerFails)
    {
        var logs = new SecurityLogs(providerFails);
        factory.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        return logs;
    }

    private sealed record Entry(EventId Id, LogLevel Level, Dictionary<string, object?> Fields, string Message, Exception? Exception);

    private sealed class SecurityLogs : ILoggerProvider
    {
        private readonly bool _providerFails;
        private readonly ConcurrentQueue<Entry> _entries = new();

        public SecurityLogs(bool providerFails)
        {
            _providerFails = providerFails;
        }

        public ILogger CreateLogger(string categoryName) => new CaptureLogger(this, categoryName);
        public void Dispose() { }
        public IEnumerable<Entry> For(SecurityAction action) => _entries.Where(e => e.Id.Id == (int)action);
        public void AssertEvent(SecurityAction action, string? userId, string actorId, Guid? resourceId = null)
        {
            var entry = For(action).Should().ContainSingle().Subject;
            entry.Fields["UserId"].Should().Be(userId);
            entry.Fields["ActorUserId"].Should().Be(actorId);
            entry.Fields["ResourceId"].Should().Be(resourceId);
            entry.Fields["Outcome"].Should().Be("Succeeded");
        }
        public void AssertNoSecrets(params string[] secrets)
        {
            _entries.Should().NotBeEmpty();
            foreach (var entry in _entries)
            {
                entry.Exception.Should().BeNull();
                entry.Id.Name.Should().Be((string)entry.Fields["SecurityAction"]!);
                var action = (SecurityAction)entry.Id.Id;
                entry.Level.Should().Be(action is SecurityAction.AuthenticationFailed
                    or SecurityAction.AccountLockedOut or SecurityAction.RefreshTokenReplayDetected
                    ? LogLevel.Warning : LogLevel.Information);
                if (action == SecurityAction.AccountLockedOut)
                {
                    entry.Fields.Keys.Should().BeEquivalentTo("SecurityAction", "Outcome", "UserId", "ActorUserId", "ResourceId", "FailedAttemptCount", "LockoutEnd", "{OriginalFormat}");
                }
                else
                {
                    entry.Fields.Keys.Should().BeEquivalentTo("SecurityAction", "Outcome", "UserId", "ActorUserId", "ResourceId", "{OriginalFormat}");
                }
                var text = entry.Message + string.Join("|", entry.Fields.Values);
                foreach (var secret in secrets)
                    text.Should().NotContain(secret);
            }
        }
        private sealed class CaptureLogger : ILogger
        {
            private readonly SecurityLogs _owner;
            private readonly string _category;

            public CaptureLogger(SecurityLogs owner, string category)
            {
                _owner = owner;
                _category = category;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (_category == SecurityEventLogger.CategoryName)
                {
                    _owner._entries.Enqueue(new(eventId, logLevel,
                        ((IEnumerable<KeyValuePair<string, object?>>)state!).ToDictionary(p => p.Key, p => p.Value), formatter(state, exception), exception));
                    if (_owner._providerFails)
                        throw new InvalidOperationException("Simulated security logging provider failure");
                }
            }
        }
    }
}
