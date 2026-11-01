using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.Activities.GetProjectList;

public sealed record ActivityUserResponse(string? UserId, string DisplayName, string? Email = null);

public sealed record ActivityResponse(
    Guid Id,
    ActivityEventType EventType,
    ActivityAction Action,
    bool IsSignificantTaskActivity,
    ActivityEntityType EntityType,
    ActivityEntitySnapshot Entity,
    DateTime OccurredAt,
    ActivityEntitySnapshot? Project,
    ActivityEntitySnapshot? Board,
    ActivityEntitySnapshot? Task,
    Guid? ParentCommentId,
    IReadOnlyList<ActivityFieldChange> FieldChanges,
    ActivityUserResponse Actor,
    ActivityUserResponse? AffectedMember,
    ActivityUserResponse? PreviousOwner,
    ActivityUserResponse? NewOwner);
