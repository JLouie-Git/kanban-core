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

public sealed class PasswordRecoveryTests
{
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
        var service = new PasswordRecoveryService(users, sender.Object, Mock.Of<ISecurityEventWriter>(),
            NullLogger<PasswordRecoveryService>.Instance);
        await service.RequestAsync(user.Email!);
        deliveredToken.Should().NotBeNullOrWhiteSpace();
        await service.ResetAsync(user.Id, deliveredToken!, "Recovered123!");
        (await users.CheckPasswordAsync(user, "Recovered123!")).Should().BeTrue();
    }

    [Theory]
    [InlineData("valid", true)]
    [InlineData("invalid", false)]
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
        var service = new PasswordRecoveryService(users, Mock.Of<IAuthenticationEmailSender>(),
            Mock.Of<ISecurityEventWriter>(), NullLogger<PasswordRecoveryService>.Instance);
        var password = scenario == "weak-password" ? "weak" : "NewPassword123!";
        if (!expected)
        {
            await FluentActions.Awaiting(() => service.ResetAsync(user.Id, token, password))
                .Should().ThrowAsync<KanbanCore.Application.Common.Exceptions.InvalidInputException>();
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
    public async Task Request_OnlySendsToActiveVerifiedAccounts_AndConcealsDeliveryFailure()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUser(users);
        var sender = new Mock<IAuthenticationEmailSender>();
        sender.Setup(s => s.SendPasswordRecoveryAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("delivery failed"));
        var service = new PasswordRecoveryService(users, sender.Object, Mock.Of<ISecurityEventWriter>(), NullLogger<PasswordRecoveryService>.Instance);
        await service.RequestAsync("unknown@example.test");
        await service.RequestAsync(user.Email!);
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        await service.RequestAsync(user.Email!);
        user.Deactivate();
        await users.UpdateAsync(user);
        await service.RequestAsync(user.Email!);
        sender.Verify(s => s.SendPasswordRecoveryAsync(user.Email!, user.Id, It.Is<string>(t => t.Length > 0), It.IsAny<CancellationToken>()), Times.Once);
    }
    private static ServiceProvider CreateProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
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

