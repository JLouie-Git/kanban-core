namespace KanbanCore.Application.Features.Activities.Common;

public sealed record ActivityFieldChangeRequest(
    string FieldName,
    string? OldValue,
    string? NewValue,
    string? OldValueLabel = null,
    string? NewValueLabel = null);
