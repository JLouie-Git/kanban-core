using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.ProjectMembers.Common;

internal static class MembershipActivity
{
    public static RecordActivityRequest Create(
        Project project, string memberId, ActivityEventType eventType, string actorId, Guid activityId)
    {
        var role = project.Members.Single(member => member.UserId == memberId).ProjectRole;
        var changes = new List<ActivityFieldChangeRequest>();
        if (eventType == ActivityEventType.MembershipAdded)
            changes.Add(new(ActivityFieldNames.ProjectMember.ProjectRole, null, role));
        else if (eventType == ActivityEventType.MembershipRemoved)
            changes.Add(new(ActivityFieldNames.ProjectMember.ProjectRole, role, null));
        else if (eventType == ActivityEventType.MembershipActivated)
            changes.Add(new(ActivityFieldNames.Common.IsActive, bool.FalseString, bool.TrueString));

        // Resolve current account names from this user reference when displaying history.
        return new(eventType, new ActivityEntitySnapshot(memberId), actorId,
            Project: new ActivityEntitySnapshot(project.Id.ToString(), project.Name),
            FieldChanges: changes, ActivityId: activityId);
    }
}
