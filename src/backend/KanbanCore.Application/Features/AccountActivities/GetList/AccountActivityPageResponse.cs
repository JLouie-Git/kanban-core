using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.AccountActivities.GetList;

public sealed record AccountActivityResponse(
    Guid Id,
    ActivityEventType EventType,
    ActivityAction Action,
    string UserId,
    DateTime OccurredAt,
    IReadOnlyList<ActivityFieldChange> FieldChanges,
    ActivityUserResponse Actor);

public sealed record AccountActivityPageResponse(
    IReadOnlyList<AccountActivityResponse> Items, bool HasMore, string? NextCursor);
