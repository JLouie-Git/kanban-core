using KanbanCore.Domain.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Domain.Entities;

/// <summary>Immutable account history, independent of project activity and live Identity relationships.</summary>
public sealed class AccountActivity
{
    public Guid Id { get; }
    public ActivityEventType EventType { get; }
    public ActivityAction Action { get; }
    public string UserId { get; }
    public string? ActorUserId { get; }
    public DateTime OccurredAt { get; }
    public IReadOnlyList<ActivityFieldChange> FieldChanges { get; }

    private AccountActivity()
    {
        UserId = null!;
        FieldChanges = null!;
    }

    public AccountActivity(ActivityEventType eventType, string userId, string? actorUserId,
        DateTime occurredAt, IReadOnlyCollection<ActivityFieldChange>? fieldChanges = null, Guid? id = null)
    {
        var classification = ActivityEventRules.Classify(eventType);
        if (classification.EntityType != ActivityEntityType.UserAccount)
            throw new ArgumentException("Account history requires an account event.", nameof(eventType));

        DomainGuard.AgainstNullOrWhiteSpace(userId, nameof(userId), "User ID is required.");

        if (actorUserId is not null)
            DomainGuard.AgainstNullOrWhiteSpace(actorUserId, nameof(actorUserId), "Actor user ID cannot be blank.");

        if (id == Guid.Empty)
            throw new ArgumentException("Activity ID cannot be empty.", nameof(id));

        if (occurredAt == default || occurredAt.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Activity timestamp must be a non-default UTC value.", nameof(occurredAt));

        var changes = fieldChanges?.ToArray() ?? [];
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var change in changes) {
            if (change is null || !AllowsField(eventType, change.FieldName) || !names.Add(change.FieldName))
                throw new ArgumentException("Account field changes must be approved and unique.", nameof(fieldChanges));
            if (change.OldValueLabel is not null || change.NewValueLabel is not null)
                throw new ArgumentException("Account field changes cannot contain labels.", nameof(fieldChanges));
        }

        Id = id ?? Guid.NewGuid();
        EventType = eventType;
        Action = classification.Action;
        UserId = userId;
        ActorUserId = actorUserId;
        OccurredAt = occurredAt;
        FieldChanges = Array.AsReadOnly(changes);
    }

    // Fail closed: password events and unknown fields cannot retain values or authentication metadata.
    public static bool AllowsField(ActivityEventType eventType, string fieldName)
    {
        return eventType switch {
            ActivityEventType.UserAccountProfileUpdated => fieldName is
                ActivityFieldNames.UserAccount.DisplayName or 
                ActivityFieldNames.UserAccount.UserName or
                ActivityFieldNames.UserAccount.PhoneNumber or 
                ActivityFieldNames.UserAccount.Email or
                ActivityFieldNames.UserAccount.EmailConfirmed,
            ActivityEventType.UserAccountEmailVerified => fieldName == ActivityFieldNames.UserAccount.EmailConfirmed,
            ActivityEventType.UserAccountActivated or ActivityEventType.UserAccountDeactivated =>
                fieldName == ActivityFieldNames.Common.IsActive,
            _ => false
        };
    }
}
