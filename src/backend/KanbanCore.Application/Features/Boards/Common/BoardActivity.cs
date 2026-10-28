using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.Boards.Common;

internal static class BoardActivity
{
    public static RecordActivityRequest Create(
        Board board,
        Project project,
        ActivityEventType eventType,
        string actorUserId,
        Guid activityId,
        IReadOnlyCollection<ActivityFieldChangeRequest>? changes = null)
    {
        var snapshot = new ActivityEntitySnapshot(board.Id.ToString(), board.Name);
        return new(eventType,
            snapshot,
            actorUserId,
            Project: new ActivityEntitySnapshot(project.Id.ToString(), project.Name),
            Board: snapshot,
            FieldChanges: changes,
            ActivityId: activityId);
    }
}
