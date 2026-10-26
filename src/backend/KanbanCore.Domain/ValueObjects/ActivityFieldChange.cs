using KanbanCore.Domain.Common;

namespace KanbanCore.Domain.ValueObjects;

public sealed record ActivityFieldChange
{
    public string FieldName { get; }
    // Actual field values, such as text, a boolean, or a referenced entity ID.
    public string? OldValue { get; }
    public string? NewValue { get; }
    // Optional readable labels, such as "Done" for a status ID, captured at the event time.
    public string? OldValueLabel { get; }
    public string? NewValueLabel { get; }

    public ActivityFieldChange(
        string fieldName,
        string? oldValue,
        string? newValue,
        string? oldValueLabel = null,
        string? newValueLabel = null)
    {
        DomainGuard.AgainstNullOrWhiteSpace(fieldName, nameof(fieldName), "Field name is required.");

        if (oldValue == newValue && oldValueLabel == newValueLabel)
            throw new ArgumentException("A field change must contain different previous and new values.");

        FieldName = fieldName;
        OldValue = oldValue;
        NewValue = newValue;
        OldValueLabel = oldValueLabel;
        NewValueLabel = newValueLabel;
    }
}
