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

namespace KanbanCore.Tests.Infrastructure;

public sealed class EmailVerificationTests
{
    [Theory]
    [InlineData("valid", true)]
    [InlineData("invalid", false)]
    [InlineData("expired", false)]
    [InlineData("wrong-user", false)]
    [InlineData("changed-stamp", false)]
    [InlineData("changed-email", false)]
    public async Task Confirmation_UsesRealIdentityTokens(string scenario, bool expected)
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUser(users);
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        if (scenario == "invalid") token = "invalid";
        if (scenario == "expired")
            scope.ServiceProvider.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>()
                .Value.TokenLifespan = TimeSpan.FromSeconds(-1);
        if (scenario == "changed-stamp") await users.UpdateSecurityStampAsync(user);
        if (scenario == "changed-email")
        {
            user.Email = "changed@example.test";
            user.NormalizedEmail = users.NormalizeEmail(user.Email);
            await users.UpdateAsync(user);
        }
        var sender = new Mock<IAuthenticationEmailSender>();
        var service = new EmailVerificationService(users, scope.ServiceProvider.GetRequiredService<AppDbContext>(), sender.Object, NullLogger<EmailVerificationService>.Instance, Mock.Of<ISecurityEventWriter>());

        (await service.ConfirmAsync(scenario == "wrong-user" ? "unknown" : user.Id, token)).Should().Be(expected);
        user.EmailConfirmed.Should().Be(expected);
        if (expected)
        {
            (await service.ConfirmAsync(user.Id, token)).Should().BeTrue();
            (await service.ConfirmAsync(user.Id, "invalid")).Should().BeFalse();
        }
    }

    [Fact]
    public async Task Request_CanResend_AndSkipsUnknownInactiveAndConfirmedAccounts()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUser(users);
        var sender = new Mock<IAuthenticationEmailSender>();
        var service = new EmailVerificationService(users, scope.ServiceProvider.GetRequiredService<AppDbContext>(), sender.Object, NullLogger<EmailVerificationService>.Instance, Mock.Of<ISecurityEventWriter>());
        await service.RequestAsync("unknown");
        await service.RequestAsync(user.Id);
        await service.RequestAsync(user.Id);
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        await service.RequestAsync(user.Id);
        user.EmailConfirmed = false;
        user.Deactivate();
        await users.UpdateAsync(user);
        await service.RequestAsync(user.Id);
        sender.Verify(s => s.SendEmailVerificationAsync(user.Email!, user.Id,
            It.Is<string>(token => !string.IsNullOrWhiteSpace(token)), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task DeliveryFailure_DoesNotRevealAccountExistence()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUser(users);
        var sender = new Mock<IAuthenticationEmailSender>();
        string? secretToken = null;
        sender.Setup(s => s.SendEmailVerificationAsync(It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string email, string id, string token, CancellationToken ct) => {
                secretToken = token;
                throw new InvalidOperationException($"provider-secret password cookie authorization {token}");
            });
        var logger = new Mock<Microsoft.Extensions.Logging.ILogger<EmailVerificationService>>();
        var events = new Mock<ISecurityEventWriter>();
        var service = new EmailVerificationService(users, scope.ServiceProvider.GetRequiredService<AppDbContext>(), sender.Object, logger.Object, events.Object);
        await service.RequestAsync(user.Id);
        user.EmailConfirmed.Should().BeFalse();
        var log = logger.Invocations.Should().ContainSingle().Subject;
        log.Arguments[2].ToString().Should().Be("Email verification delivery failed.");
        log.Arguments[3].Should().BeNull();
        log.Arguments[2].ToString().Should().NotContain(secretToken!);
        events.Verify(e => e.Write(new SecurityEvent(SecurityAction.EmailVerificationRequested, SecurityOutcome.Succeeded)), Times.Once);
    }

    private static ServiceProvider CreateProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddIdentityCore<ApplicationUser>(options =>
                options.Tokens.EmailConfirmationTokenProvider = EmailConfirmationTokenProvider.ProviderName)
            .AddEntityFrameworkStores<AppDbContext>().AddDefaultTokenProviders()
            .AddTokenProvider<EmailConfirmationTokenProvider>(EmailConfirmationTokenProvider.ProviderName);
        return services.BuildServiceProvider();
    }

    private static async Task<ApplicationUser> CreateUser(UserManager<ApplicationUser> users)
    {
        var user = new ApplicationUser { UserName = "verification", Email = "verification@example.test" };
        (await users.CreateAsync(user, "Password123!")).Succeeded.Should().BeTrue();
        return user;
    }
}
