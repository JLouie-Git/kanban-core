using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.Statuses.Common;

internal static class StatusActivity
{
    public static RecordActivityRequest Create(
        Status status,
        Board board,
        ActivityEventType eventType,
        string actorUserId,
        Guid activityId,
        IReadOnlyCollection<ActivityFieldChangeRequest>? changes = null)
        => new(eventType,
            new ActivityEntitySnapshot(status.Id.ToString(), status.Name),
            actorUserId,
            Project: new ActivityEntitySnapshot(board.ProjectId.ToString(), board.Project.Name),
            Board: new ActivityEntitySnapshot(board.Id.ToString(), board.Name),
            FieldChanges: changes,
            ActivityId: activityId);
}
