using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Me.ChangeEmail;
using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.Update;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Options;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace KanbanCore.IntegrationTests.Services;

public sealed class UserAccountActivityTests : IntegrationTestBase
{
    private const string Password = "Password123!";
    private const string NewPassword = "ChangedPassword456!";

    public UserAccountActivityTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task AccountAndProjectHistory_UseSeparateTables()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(users);
        await scope.ServiceProvider.GetRequiredService<IUserProfileService>()
            .UpdateProfileByIdAsync(new("original", "Changed", "111", user.ConcurrencyStamp!), user.Id, default);

        await using var kanban = CreateKanbanDbContext();
        (await kanban.Activities.CountAsync()).Should().Be(0);
        var projectId = Guid.NewGuid().ToString();
        var snapshot = new ActivityEntitySnapshot(projectId, "Project");
        var projectActivity = new Activity(ActivityEventType.ProjectCreated, snapshot, user.Id, DateTime.UtcNow, project: snapshot);
        kanban.Activities.Add(projectActivity);
        await kanban.SaveChangesAsync();

        await using var identity = CreateAppDbContext();
        var accountActivity = await identity.AccountActivities.SingleAsync();
        accountActivity.UserId.Should().Be(user.Id);
        identity.Model.FindEntityType(typeof(Activity)).Should().BeNull();
        kanban.Model.FindEntityType(typeof(AccountActivity)).Should().BeNull();
        (await kanban.Activities.SingleAsync()).Id.Should().Be(projectActivity.Id);
        (await kanban.Activities.AnyAsync(activity => activity.Id == accountActivity.Id)).Should().BeFalse();


    }

    [Fact]
    public async Task ProfileAndEmailChanges_RecordOnlyChangedProfileFieldsInAccountScope()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(users);
        var service = scope.ServiceProvider.GetRequiredService<IUserProfileService>();

        await service.UpdateProfileByIdAsync(new("renamed", "New Name", "222", user.ConcurrencyStamp!), user.Id, default);
        await service.ChangeMyEmailAsync(new("new@example.test", Password, user.ConcurrencyStamp!), user.Id, default);

        await using var observer = CreateAppDbContext();
        var activities = await observer.AccountActivities.OrderBy(activity => activity.OccurredAt).ToListAsync();
        activities.Should().HaveCount(2);
        activities[0].EventType.Should().Be(ActivityEventType.UserAccountProfileUpdated);
        activities[1].EventType.Should().Be(ActivityEventType.UserAccountEmailChanged);
        activities[0].FieldChanges.Select(change => change.FieldName).Should().BeEquivalentTo(
            [ActivityFieldNames.UserAccount.DisplayName, ActivityFieldNames.UserAccount.UserName, ActivityFieldNames.UserAccount.PhoneNumber]);
        activities[0].FieldChanges.Should().Contain(change => change.FieldName == ActivityFieldNames.UserAccount.DisplayName &&
            change.OldValue == "Original Name" && change.NewValue == "New Name");
        activities[1].FieldChanges.Should().BeEmpty();
        JsonSerializer.Serialize(activities).Should().NotContain("original@example.test").And.NotContain("new@example.test");
        user.EmailConfirmed.Should().BeFalse();
        AssertAccountScope(activities, user.Id, user.Id);
        AssertNoSecrets(activities, user);
    }

    [Theory]
    [InlineData("no-change")]
    [InlineData("normalized-name")]
    [InlineData("stale-profile")]
    [InlineData("duplicate-name")]
    [InlineData("same-email")]
    [InlineData("wrong-password")]
    [InlineData("duplicate-email")]
    [InlineData("stale-email")]
    [InlineData("same-password")]
    [InlineData("weak-password")]
    [InlineData("inactive")]
    public async Task RejectedChanges_DoNotPersistActivitiesEvenOnSubsequentSave(string scenario)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(users);
        var other = new ApplicationUser { UserName = "other", Email = "other@example.test" };
        (await users.CreateAsync(other, Password)).Succeeded.Should().BeTrue();
        var service = scope.ServiceProvider.GetRequiredService<IUserProfileService>();
        Func<Task> operation = scenario switch {
            "no-change" => () => service.UpdateProfileByIdAsync(new("original", "Original Name", "111", user.ConcurrencyStamp!), user.Id, default),
            "normalized-name" => () => service.UpdateProfileByIdAsync(new("ORIGINAL", "Original Name", "111", user.ConcurrencyStamp!), user.Id, default),
            "stale-profile" => () => service.UpdateProfileByIdAsync(new("original", "Changed", "111", "stale"), user.Id, default),
            "duplicate-name" => () => service.UpdateProfileByIdAsync(new("other", "Original Name", "111", user.ConcurrencyStamp!), user.Id, default),
            "same-email" => () => service.ChangeMyEmailAsync(new("ORIGINAL@example.test", Password, user.ConcurrencyStamp!), user.Id, default),
            "wrong-password" => () => service.ChangeMyEmailAsync(new("new@example.test", "wrong", user.ConcurrencyStamp!), user.Id, default),
            "duplicate-email" => () => service.ChangeMyEmailAsync(new("other@example.test", Password, user.ConcurrencyStamp!), user.Id, default),
            "stale-email" => () => service.ChangeMyEmailAsync(new("new@example.test", Password, "stale"), user.Id, default),
            "same-password" => () => service.ChangeMyPasswordAsync(new(Password, Password), user.Id, default),
            "weak-password" => () => service.ChangeMyPasswordAsync(new(Password, "weak"), user.Id, default),
            _ => () => service.ChangeMyPasswordAsync(new(Password, NewPassword), user.Id, default)
        };
        if (scenario == "inactive") {
            user.Deactivate();
            await db.SaveChangesAsync();
        }

        await operation.Should().ThrowAsync<Exception>();
        db.AccountActivities.Local.Should().BeEmpty();
        // Discard rejected account mutations, then ensure no abandoned activity can be saved later.
        db.ChangeTracker.Clear();
        await db.SaveChangesAsync();
        await using var observer = CreateAppDbContext();
        (await observer.AccountActivities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task PasswordChangeAndRecovery_RecordEventsOnly_AndExcludeAllCredentials()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(users);
        var oldHash = user.PasswordHash!;
        var oldStamp = user.SecurityStamp!;
        db.RefreshTokens.Add(new RefreshToken {
            Id = Guid.NewGuid(), UserId = user.Id, TokenHash = "secret-refresh-hash",
            CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddDays(1)
        });
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<IUserProfileService>()
            .ChangeMyPasswordAsync(new(Password, NewPassword), user.Id, default);
        db.ChangeTracker.Clear();
        user = (await users.FindByIdAsync(user.Id))!;
        var resetToken = await users.GeneratePasswordResetTokenAsync(user);
        var recovery = scope.ServiceProvider.GetRequiredService<IPasswordRecoveryService>();
        await recovery.ResetAsync(user.Id, resetToken, Password);
        var replay = () => recovery.ResetAsync(user.Id, resetToken, NewPassword);
        await replay.Should().ThrowAsync<InvalidInputException>();

        await using var observer = CreateAppDbContext();
        var activities = await observer.AccountActivities.ToListAsync();
        activities.Should().HaveCount(2).And.OnlyContain(activity =>
            activity.EventType == ActivityEventType.UserAccountPasswordChanged && activity.FieldChanges.Count == 0);
        AssertAccountScope(activities, user.Id, user.Id);
        AssertNoSecrets(activities, user, oldHash, oldStamp, resetToken, "secret-refresh-hash");
        (await db.RefreshTokens.SingleAsync()).RevokedAt.Should().NotBeNull();
        (await users.CheckPasswordAsync(user, Password)).Should().BeTrue();
    }

    [Fact]
    public async Task RecoveryWithSamePassword_PreservesExistingSuccessBehaviorWithoutActivity()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(users);
        var token = await users.GeneratePasswordResetTokenAsync(user);
        await scope.ServiceProvider.GetRequiredService<IPasswordRecoveryService>().ResetAsync(user.Id, token, Password);
        (await users.CheckPasswordAsync(user, Password)).Should().BeTrue();
        await using var observer = CreateAppDbContext();
        (await observer.AccountActivities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task EmailVerification_RecordsOneTransition_AndSkipsRequestsFailuresAndReplays()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(users, verified: false);
        var verification = scope.ServiceProvider.GetRequiredService<IEmailVerificationService>();
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        await verification.RequestAsync("unknown");
        (await verification.ConfirmAsync(user.Id, "invalid")).Should().BeFalse();
        (await verification.ConfirmAsync(user.Id, token)).Should().BeTrue();
        (await verification.ConfirmAsync(user.Id, token)).Should().BeTrue();
        (await verification.ConfirmAsync(user.Id, "invalid")).Should().BeFalse();
        await verification.RequestAsync(user.Id);
        await using var observer = CreateAppDbContext();
        var activities = await observer.AccountActivities.ToListAsync();
        activities.Should().ContainSingle().Which.EventType.Should().Be(ActivityEventType.UserAccountEmailVerified);
        activities[0].FieldChanges.Should().ContainSingle(change =>
            change.FieldName == ActivityFieldNames.UserAccount.EmailConfirmed && change.OldValue == "False" && change.NewValue == "True");
        AssertAccountScope(activities, user.Id, user.Id);
        AssertNoSecrets(activities, user, token);
    }

    [Fact]
    public async Task ConcurrentEmailVerification_RecordsOnlyTheWinningTransition()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var seedScope = factory.Services.CreateScope();
        var users = seedScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(users, verified: false);
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        using var firstScope = factory.Services.CreateScope();
        using var secondScope = factory.Services.CreateScope();
        // Both requests read the unverified account before either attempts to save.
        await firstScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(user.Id);
        await secondScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(user.Id);
        var results = await Task.WhenAll(
            firstScope.ServiceProvider.GetRequiredService<IEmailVerificationService>().ConfirmAsync(user.Id, token),
            secondScope.ServiceProvider.GetRequiredService<IEmailVerificationService>().ConfirmAsync(user.Id, token));
        results.Should().ContainSingle(result => result);
        foreach (var scope in new[] { firstScope, secondScope }) {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AccountActivities.Local.Should().OnlyContain(activity => db.Entry(activity).State == EntityState.Unchanged);
        }
        await using var observer = CreateAppDbContext();
        (await observer.AccountActivities.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task AccountLifecycle_RecordsOnlyTransitions_WithAdministratorActor()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(users);
        await using var kanban = CreateKanbanDbContext();
        var service = new UserService(kanban, db, Options.Create(new ProjectOptions()), new CurrentUser("admin"));
        (await service.DeactivateUserAsync(user.Id, default)).Should().BeTrue();
        (await service.DeactivateUserAsync(user.Id, default)).Should().BeFalse();
        await using (var inactiveObserver = CreateAppDbContext()) {
            (await inactiveObserver.Users.SingleAsync(account => account.Id == user.Id)).IsActive.Should().BeFalse();
            var inactiveHistory = await inactiveObserver.AccountActivities.Where(activity => activity.UserId == user.Id).ToListAsync();
            inactiveHistory.Should().ContainSingle().Which.ActorUserId.Should().Be("admin");
            (await inactiveObserver.AccountActivities.AnyAsync(activity => activity.UserId == "admin")).Should().BeFalse();
        }
        (await service.ReactivateUserAsync(user.Id, default)).Should().BeTrue();
        (await service.ReactivateUserAsync(user.Id, default)).Should().BeFalse();
        await using var observer = CreateAppDbContext();
        var activities = await observer.AccountActivities.ToListAsync();
        activities.Select(activity => activity.EventType).Should().BeEquivalentTo(
            [ActivityEventType.UserAccountDeactivated, ActivityEventType.UserAccountActivated]);
        activities.Should().OnlyContain(activity => activity.FieldChanges.Count == 1 &&
            activity.FieldChanges[0].FieldName == ActivityFieldNames.Common.IsActive);
        AssertAccountScope(activities, user.Id, "admin");
        (await observer.AccountActivities.AnyAsync(activity => activity.UserId == "admin")).Should().BeFalse();
        (await kanban.Activities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task AccountAndActivity_RollBackTogether_AndExistingHistoryIsImmutable()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(users);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await scope.ServiceProvider.GetRequiredService<IUserProfileService>()
                .UpdateProfileByIdAsync(new("original", "Rolled Back", "111", user.ConcurrencyStamp!), user.Id, default);
            await transaction.RollbackAsync();
        });
        db.ChangeTracker.Clear();
        user = (await users.FindByIdAsync(user.Id))!;
        user.DisplayName.Should().Be("Original Name");
        (await db.AccountActivities.CountAsync()).Should().Be(0);
        await scope.ServiceProvider.GetRequiredService<IUserProfileService>()
            .UpdateProfileByIdAsync(new("original", "Committed", "111", user.ConcurrencyStamp!), user.Id, default);
        db.AccountActivities.Remove(await db.AccountActivities.SingleAsync());
        await FluentActions.Awaiting(() => db.SaveChangesAsync()).Should().ThrowAsync<InvalidOperationException>();
        FluentActions.Invoking(() => db.SaveChanges()).Should().Throw<InvalidOperationException>();
        await using var observer = CreateAppDbContext();
        (await observer.AccountActivities.CountAsync()).Should().Be(1);
    }

    private static async Task<ApplicationUser> CreateUserAsync(UserManager<ApplicationUser> users, bool verified = true)
    {
        var user = new ApplicationUser {
            UserName = "original", Email = "original@example.test", PhoneNumber = "111", EmailConfirmed = verified
        };
        user.SetDisplayName("Original Name");
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();
        return user;
    }

    private static void AssertAccountScope(IEnumerable<AccountActivity> activities, string userId, string actorId)
    {
        activities.Should().OnlyContain(activity => activity.UserId == userId && activity.ActorUserId == actorId);
    }

    private static void AssertNoSecrets(IEnumerable<AccountActivity> activities, ApplicationUser user, params string[] secrets)
    {
        var json = JsonSerializer.Serialize(activities);
        foreach (var secret in secrets.Concat([Password, NewPassword, user.PasswordHash!, user.SecurityStamp!, user.ConcurrencyStamp!]))
            json.Should().NotContain(secret);
        json.Should().NotContain("PasswordHash").And.NotContain("SecurityStamp").And.NotContain("ConcurrencyStamp");
    }

    private sealed record CurrentUser(string UserId) : ICurrentUser;
}
