using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using KanbanCore.Api.HostedServices;
using KanbanCore.Infrastructure.Options;

namespace KanbanCore.Tests.Infrastructure;

public sealed class PasswordRecoveryTests
{
    [Fact]
    public async Task Requests_CompleteWhileBackgroundDeliveryIsBlocked()
    {
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sender = new Mock<IAuthenticationEmailSender>();
        sender.Setup(s => s.SendPasswordRecoveryAsync(It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async (string email, string userId, string token, CancellationToken ct) => {
                sending.TrySetResult();
                await release.Task.WaitAsync(ct);
            });
        using var provider = CreateProvider(sender.Object);
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUser(users);
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        var recovery = scope.ServiceProvider.GetRequiredService<PasswordRecoveryService>();
        using var worker = new PasswordRecoveryHostedService(provider.GetRequiredService<PasswordRecoveryQueue>(),
            provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<PasswordRecoveryHostedService>.Instance);
        await worker.StartAsync(CancellationToken.None);
        try {
            recovery.RequestAsync(user.Email!).IsCompletedSuccessfully.Should().BeTrue();
            await sending.Task.WaitAsync(TimeSpan.FromSeconds(10));
            recovery.RequestAsync("unknown@example.test").IsCompletedSuccessfully.Should().BeTrue();
            recovery.RequestAsync(user.Email!).IsCompletedSuccessfully.Should().BeTrue();
        } finally {
            release.TrySetResult();
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Requests_QueueAllAddressesWithoutLookingUpAccounts_AndDoNotWaitWhenFull()
    {
        using var provider = CreateProvider(queueCapacity: 1);
        using var scope = provider.CreateScope();
        var recovery = scope.ServiceProvider.GetRequiredService<PasswordRecoveryService>();
        // There are no accounts; even an unknown address must take the enqueue path.
        recovery.RequestAsync("unknown@example.test").IsCompletedSuccessfully.Should().BeTrue();
        recovery.RequestAsync("another@example.test").IsCompletedSuccessfully.Should().BeTrue();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = provider.GetRequiredService<PasswordRecoveryQueue>()
            .ReadAllAsync(timeout.Token).GetAsyncEnumerator();
        (await reader.MoveNextAsync()).Should().BeTrue();
        reader.Current.Should().Be("unknown@example.test");
    }

    [Fact]
    public async Task BackgroundWorker_ContinuesAfterDeliveryFailure_AndDeliversAValidToken()
    {
        var delivered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deliveryAttempts = 0;
        var sender = new Mock<IAuthenticationEmailSender>();
        sender.Setup(s => s.SendPasswordRecoveryAsync(It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string email, string userId, string token, CancellationToken ct) => {
                if (Interlocked.Increment(ref deliveryAttempts) == 1)
                    throw new InvalidOperationException("delivery failed");
                delivered.TrySetResult(token);
                return Task.CompletedTask;
            });
        using var provider = CreateProvider(sender.Object);
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUser(users);
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        var recovery = scope.ServiceProvider.GetRequiredService<PasswordRecoveryService>();
        using var worker = new PasswordRecoveryHostedService(provider.GetRequiredService<PasswordRecoveryQueue>(),
            provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<PasswordRecoveryHostedService>.Instance);
        await worker.StartAsync(CancellationToken.None);
        try {
            await recovery.RequestAsync(user.Email!);
            await recovery.RequestAsync("unknown@example.test");
            await recovery.RequestAsync(user.Email!);
            var token = await delivered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await recovery.ResetAsync(user.Id, token, "Recovered123!");
            (await users.CheckPasswordAsync(user, "Recovered123!")).Should().BeTrue();
            sender.Verify(s => s.SendPasswordRecoveryAsync(user.Email!, user.Id,
                It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        } finally {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task RecoveryEmail_ContainsATokenThatCanResetThePassword()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUser(users);
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        string? deliveredToken = null;
        var sender = new Mock<IAuthenticationEmailSender>();
        sender.Setup(s => s.SendPasswordRecoveryAsync(user.Email!, user.Id, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, CancellationToken>((email, userId, token, ct) => deliveredToken = token)
            .Returns(Task.CompletedTask);
        var service = new PasswordRecoveryService(users, scope.ServiceProvider.GetRequiredService<AppDbContext>(), sender.Object, Mock.Of<ISecurityEventWriter>(),
            NullLogger<PasswordRecoveryService>.Instance, CreateQueue());
        await service.DeliverAsync(user.Email!);
        deliveredToken.Should().NotBeNullOrWhiteSpace();
        await service.ResetAsync(user.Id, deliveredToken!, "Recovered123!");
        (await users.CheckPasswordAsync(user, "Recovered123!")).Should().BeTrue();
    }

    [Theory]
    [InlineData("valid", true)]
    [InlineData("invalid", false)]
    [InlineData("unknown", false)]
    [InlineData("expired", false)]
    [InlineData("changed-email", false)]
    [InlineData("changed-stamp", false)]
    [InlineData("unverified", false)]
    [InlineData("inactive", false)]
    [InlineData("weak-password", false)]
    public async Task Reset_UsesIdentityValidationAndInvalidatesOldCredentials(string scenario, bool expected)
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUser(users);
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        var oldStamp = user.SecurityStamp;
        var token = await users.GeneratePasswordResetTokenAsync(user);
        if (scenario == "invalid") token = "invalid";
        if (scenario == "expired")
            scope.ServiceProvider.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>().Value.TokenLifespan = TimeSpan.FromSeconds(-1);
        if (scenario == "changed-email") user.Email = "changed@example.test";
        if (scenario == "unverified") user.EmailConfirmed = false;
        if (scenario == "inactive") user.Deactivate();
        if (scenario == "changed-stamp") await users.UpdateSecurityStampAsync(user);
        await users.UpdateAsync(user);
        var service = new PasswordRecoveryService(users, scope.ServiceProvider.GetRequiredService<AppDbContext>(), Mock.Of<IAuthenticationEmailSender>(),
            Mock.Of<ISecurityEventWriter>(), NullLogger<PasswordRecoveryService>.Instance, CreateQueue());
        var password = scenario == "weak-password" ? "weak" : "NewPassword123!";
        if (!expected)
        {
            await FluentActions.Awaiting(() => service.ResetAsync(scenario == "unknown" ? "unknown" : user.Id, token, password))
                .Should().ThrowAsync<KanbanCore.Application.Common.Exceptions.InvalidInputException>()
                .WithMessage("Unable to reset your password with the provided details.");
            (await users.CheckPasswordAsync(user, "Password123!")).Should().BeTrue();
            return;
        }
        await service.ResetAsync(user.Id, token, password);
        user.SecurityStamp.Should().NotBe(oldStamp);
        (await users.CheckPasswordAsync(user, password)).Should().BeTrue();
        (await users.CheckPasswordAsync(user, "Password123!")).Should().BeFalse();
        await FluentActions.Awaiting(() => service.ResetAsync(user.Id, token, password))
            .Should().ThrowAsync<KanbanCore.Application.Common.Exceptions.InvalidInputException>();
    }

    [Fact]
    public async Task Delivery_OnlySendsToActiveVerifiedAccounts_AndHandlesFailure()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUser(users);
        var sender = new Mock<IAuthenticationEmailSender>();
        sender.Setup(s => s.SendPasswordRecoveryAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("delivery failed"));
        var service = new PasswordRecoveryService(users, scope.ServiceProvider.GetRequiredService<AppDbContext>(), sender.Object, Mock.Of<ISecurityEventWriter>(), NullLogger<PasswordRecoveryService>.Instance, CreateQueue());
        await service.DeliverAsync("unknown@example.test");
        await service.DeliverAsync(user.Email!);
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        await service.DeliverAsync(user.Email!);
        user.Deactivate();
        await users.UpdateAsync(user);
        await service.DeliverAsync(user.Email!);
        sender.Verify(s => s.SendPasswordRecoveryAsync(user.Email!, user.Id, It.Is<string>(t => t.Length > 0), It.IsAny<CancellationToken>()), Times.Once);
    }
    [Fact]
    public async Task DeliveryFailure_LogsNoProviderSecrets_AndRejectionRecordsOnlyBoundedMetadata()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUser(users);
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        var sender = new Mock<IAuthenticationEmailSender>();
        sender.Setup(s => s.SendPasswordRecoveryAsync(It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string email, string id, string token, CancellationToken ct) =>
                throw new InvalidOperationException($"{token} password cookie authorization provider-secret"));
        var logger = new Mock<Microsoft.Extensions.Logging.ILogger<PasswordRecoveryService>>();
        var events = new Mock<ISecurityEventWriter>();
        var service = new PasswordRecoveryService(users, scope.ServiceProvider.GetRequiredService<AppDbContext>(), sender.Object, events.Object, logger.Object, CreateQueue());

        await service.DeliverAsync(user.Email!);
        var log = logger.Invocations.Should().ContainSingle().Subject;
        log.Arguments[2].ToString().Should().Be("Password recovery delivery failed.");
        log.Arguments[3].Should().BeNull();
        await FluentActions.Awaiting(() => service.ResetAsync(user.Id, "secret-reset-token", "secret-password"))
            .Should().ThrowAsync<KanbanCore.Application.Common.Exceptions.InvalidInputException>();
        events.Verify(e => e.Write(new SecurityEvent(SecurityAction.PasswordResetRejected, SecurityOutcome.Rejected)), Times.Once);
        events.VerifyNoOtherCalls();
    }

    private static PasswordRecoveryQueue CreateQueue() =>
        new(Microsoft.Extensions.Options.Options.Create(new KanbanCore.Infrastructure.Options.PasswordRecoveryOptions()));

    private static ServiceProvider CreateProvider(IAuthenticationEmailSender? sender = null, int queueCapacity = 100)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        var databaseName = Guid.NewGuid().ToString();
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(databaseName));
        services.AddSingleton<IAuthenticationEmailSender>(sender ?? Mock.Of<IAuthenticationEmailSender>());
        services.AddSingleton(Mock.Of<ISecurityEventWriter>());
        services.Configure<PasswordRecoveryOptions>(options => options.QueueCapacity = queueCapacity);
        services.AddSingleton<PasswordRecoveryQueue>();
        services.AddScoped<PasswordRecoveryService>();
        services.AddIdentityCore<ApplicationUser>(options =>
                options.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.ProviderName)
            .AddEntityFrameworkStores<AppDbContext>().AddDefaultTokenProviders()
            .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.ProviderName);
        return services.BuildServiceProvider();
    }

    private static async Task<ApplicationUser> CreateUser(UserManager<ApplicationUser> users)
    {
        var user = new ApplicationUser { UserName = "verification", Email = "verification@example.test" };
        (await users.CreateAsync(user, "Password123!")).Succeeded.Should().BeTrue();
        return user;
    }
}
