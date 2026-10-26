using KanbanCore.Domain.Enums;

namespace KanbanCore.Domain.ValueObjects;

public sealed record ActivityEventClassification(
    ActivityAction Action,
    ActivityEntityType EntityType,
    bool IsSignificantTaskActivity);
