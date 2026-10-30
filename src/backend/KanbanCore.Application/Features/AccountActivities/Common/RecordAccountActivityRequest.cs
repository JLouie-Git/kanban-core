using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.AccountActivities.Common;

public sealed record RecordAccountActivityRequest(
    ActivityEventType EventType,
    string UserId,
    string? ActorUserId,
    IReadOnlyCollection<ActivityFieldChangeRequest>? FieldChanges = null,
    Guid? ActivityId = null);
