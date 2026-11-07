using FluentAssertions;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Tests.Domain;

public sealed class AccountActivityTests
{
    private static readonly DateTime Now = new(2026, 10, 30, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Constructor_RetainsAccountReferencesAndCopiesChanges()
    {
        var changes = new List<ActivityFieldChange> { new(ActivityFieldNames.UserAccount.DisplayName, "Old", "New") };
        var id = Guid.NewGuid();
        var activity = new AccountActivity(ActivityEventType.UserAccountProfileUpdated, "subject", "admin", Now, changes, id);
        changes.Clear();

        activity.Id.Should().Be(id);
        activity.UserId.Should().Be("subject");
        activity.ActorUserId.Should().Be("admin");
        activity.Action.Should().Be(ActivityAction.Updated);
        activity.OccurredAt.Should().Be(Now);
        activity.FieldChanges.Should().ContainSingle().Which.NewValue.Should().Be("New");
        FluentActions.Invoking(() => ((IList<ActivityFieldChange>)activity.FieldChanges).Clear())
            .Should().Throw<NotSupportedException>();
    }

    [Theory]
    [InlineData(ActivityEventType.ProjectCreated)]
    [InlineData(ActivityEventType.TaskUpdated)]
    [InlineData(ActivityEventType.MembershipRemoved)]
    public void Constructor_RejectsNonAccountEvents(ActivityEventType eventType)
    {
        FluentActions.Invoking(() => new AccountActivity(eventType, "subject", null, Now))
            .Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("Password")]
    [InlineData("PasswordHash")]
    [InlineData("OTP")]
    [InlineData("AccessToken")]
    [InlineData("RefreshToken")]
    [InlineData("SecurityStamp")]
    [InlineData("ConcurrencyStamp")]
    [InlineData("AuthenticatorKey")]
    [InlineData("UnknownAuthenticationSecret")]
    public void Constructor_RejectsAuthenticationFields(string field)
    {
        FluentActions.Invoking(() => new AccountActivity(ActivityEventType.UserAccountProfileUpdated,
            "subject", "subject", Now, [new(field, "old-secret", "new-secret")]))
            .Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Constructor_PasswordEventsCannotContainAnyFieldValues()
    {
        new AccountActivity(ActivityEventType.UserAccountPasswordChanged, "subject", null, Now)
            .FieldChanges.Should().BeEmpty();
        FluentActions.Invoking(() => new AccountActivity(ActivityEventType.UserAccountPasswordChanged,
            "subject", "subject", Now, [new(ActivityFieldNames.UserAccount.DisplayName, "old", "new")]))
            .Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Constructor_RejectsDuplicateFieldsAndLabels()
    {
        var change = new ActivityFieldChange(ActivityFieldNames.UserAccount.Email, "old", "new");
        FluentActions.Invoking(() => new AccountActivity(ActivityEventType.UserAccountProfileUpdated,
            "subject", null, Now, [change, change])).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new AccountActivity(ActivityEventType.UserAccountProfileUpdated,
            "subject", null, Now, [new(ActivityFieldNames.UserAccount.Email, "old", "new", "secret-label")]))
            .Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("user")]
    [InlineData("actor")]
    [InlineData("id")]
    [InlineData("timestamp")]
    [InlineData("non-utc")]
    public void Constructor_RejectsInvalidIdentityAndTimestamp(string scenario)
    {
        var occurredAt = Now;
        if (scenario == "timestamp")
            occurredAt = default;
        else if (scenario == "non-utc")
            occurredAt = DateTime.SpecifyKind(Now, DateTimeKind.Unspecified);
        FluentActions.Invoking(() => new AccountActivity(ActivityEventType.UserAccountCreated,
            scenario == "user" ? " " : "subject", scenario == "actor" ? " " : null, occurredAt,
            id: scenario == "id" ? Guid.Empty : null)).Should().Throw<ArgumentException>();
    }
}
