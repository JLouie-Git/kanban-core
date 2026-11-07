using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.AccountActivities.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Tests.Application.AccountActivities;

public sealed class AccountActivityRecorderTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 30, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(ActivityEventType.UserAccountProfileUpdated)]
    [InlineData(ActivityEventType.UserAccountPasswordChanged)]
    [InlineData(ActivityEventType.UserAccountEmailVerified)]
    [InlineData(ActivityEventType.UserAccountCreated)]
    [InlineData(ActivityEventType.UserAccountEmailChanged)]
    [InlineData(ActivityEventType.UserAccountActivated)]
    [InlineData(ActivityEventType.UserAccountDeactivated)]
    public void Record_ExcludesSecretFieldsAndLabels(ActivityEventType eventType)
    {
        var repository = new Repository();
        var recorder = new AccountActivityRecorder(repository, new Clock());
        var fields = new[] { "Password", "PasswordHash", "OTP", "Token", "SecurityStamp", "ConcurrencyStamp", "AuthenticatorKey" };
        recorder.Record(new(eventType, "subject", "actor", fields.Select(field =>
            new ActivityFieldChangeRequest(field, "old-secret", "new-secret", "old-secret-label", "new-secret-label")).ToArray()));

        var activity = repository.Activities.Should().ContainSingle().Subject;
        activity.FieldChanges.Should().BeEmpty();
        JsonSerializer.Serialize(activity).Should().NotContain("secret");
        activity.UserId.Should().Be("subject");
        activity.ActorUserId.Should().Be("actor");
        activity.OccurredAt.Should().Be(Now.UtcDateTime);
    }

    [Fact]
    public void Record_RetainsApprovedChangedValues_WithoutLabels()
    {
        var repository = new Repository();
        var recorder = new AccountActivityRecorder(repository, new Clock());
        var id = Guid.NewGuid();
        recorder.Record(new(ActivityEventType.UserAccountProfileUpdated, "subject", null,
            [new(ActivityFieldNames.UserAccount.DisplayName, "Old", "New", "secret-label", "secret-label"),
             new(ActivityFieldNames.UserAccount.PhoneNumber, "111", "222"),
             new(ActivityFieldNames.UserAccount.EmailConfirmed, "True", "False"),
             new(ActivityFieldNames.UserAccount.UserName, "same", "same"),
             new("ProjectId", "old", "new")], id));

        var activity = repository.Activities.Should().ContainSingle().Subject;
        activity.Id.Should().Be(id);
        activity.ActorUserId.Should().BeNull();
        activity.FieldChanges.Select(change => change.FieldName).Should().BeEquivalentTo(
            [ActivityFieldNames.UserAccount.DisplayName, ActivityFieldNames.UserAccount.PhoneNumber, ActivityFieldNames.UserAccount.EmailConfirmed]);
        activity.FieldChanges.Should().OnlyContain(change => change.OldValueLabel == null && change.NewValueLabel == null);
        JsonSerializer.Serialize(activity).Should().NotContain("secret-label");
    }

    [Fact]
    public void Record_PasswordChangeDropsEvenApprovedProfileFields()
    {
        var repository = new Repository();
        new AccountActivityRecorder(repository, new Clock()).Record(new(ActivityEventType.UserAccountPasswordChanged,
            "subject", "subject", [new(ActivityFieldNames.UserAccount.Email, "old-secret", "new-secret")]));
        repository.Activities.Should().ContainSingle().Which.FieldChanges.Should().BeEmpty();
    }

    [Theory]
    [InlineData(ActivityEventType.UserAccountProfileUpdated)]
    [InlineData(ActivityEventType.UserAccountEmailChanged)]
    public void Record_EmailAddressesAreExcluded(ActivityEventType eventType)
    {
        var repository = new Repository();
        new AccountActivityRecorder(repository, new Clock()).Record(new(eventType, "subject", "subject",
            [new(ActivityFieldNames.UserAccount.Email, "old@example.test", "new@example.test")]));

        var activity = repository.Activities.Should().ContainSingle().Subject;
        activity.EventType.Should().Be(eventType);
        activity.FieldChanges.Should().BeEmpty();
        JsonSerializer.Serialize(activity).Should().NotContain("@example.test");
    }

    private sealed class Repository : IAccountActivityRepository
    {
        public List<AccountActivity> Activities { get; } = [];
        public void Add(AccountActivity activity) => Activities.Add(activity);
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
