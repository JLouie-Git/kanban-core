using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.Activities.Common;

public sealed record RecordActivityRequest(
    ActivityEventType EventType,
    ActivityEntitySnapshot Entity,
    string? ActorUserId,
    ActivityEntitySnapshot? Project = null,
    ActivityEntitySnapshot? Board = null,
    ActivityEntitySnapshot? Task = null,
    IReadOnlyCollection<ActivityFieldChangeRequest>? FieldChanges = null,
    Guid? ActivityId = null,
    Guid? ParentCommentId = null);
