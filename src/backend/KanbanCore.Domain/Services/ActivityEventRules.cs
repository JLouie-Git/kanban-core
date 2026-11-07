using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Domain.Services;

public static class ActivityEventRules
{
    // Only explicitly routine task events may pass the deletion history check.
    // Building this list classifies every enum value, so new events require a policy decision.
    public static IReadOnlyList<ActivityEventType> RoutineTaskEventTypes { get; } = Array.AsReadOnly(
        Enum.GetValues<ActivityEventType>()
            .Where(eventType => {
                var classification = Classify(eventType);
                return classification.EntityType == ActivityEntityType.Task && !classification.IsSignificantTaskActivity;
            })
            .ToArray());

    // Significance belongs to the business event, not its general action or descriptive text.
    // Unknown events fail explicitly so extending the enum also requires a policy decision.
    public static ActivityEventClassification Classify(ActivityEventType eventType) => eventType switch
    {
        // User Accounts
        ActivityEventType.UserAccountCreated => new(ActivityAction.Created, ActivityEntityType.UserAccount, false),
        ActivityEventType.UserAccountProfileUpdated => new(ActivityAction.Updated, ActivityEntityType.UserAccount, false),
        ActivityEventType.UserAccountEmailChanged => new(ActivityAction.Updated, ActivityEntityType.UserAccount, false),
        ActivityEventType.UserAccountPasswordChanged => new(ActivityAction.Updated, ActivityEntityType.UserAccount, false),
        ActivityEventType.UserAccountEmailVerified => new(ActivityAction.Updated, ActivityEntityType.UserAccount, false),
        ActivityEventType.UserAccountActivated => new(ActivityAction.Activated, ActivityEntityType.UserAccount, false),
        ActivityEventType.UserAccountDeactivated => new(ActivityAction.Deactivated, ActivityEntityType.UserAccount, false),
        ActivityEventType.UserAccountDeleted => new(ActivityAction.Deleted, ActivityEntityType.UserAccount, false),

        // Projects
        ActivityEventType.ProjectCreated => new(ActivityAction.Created, ActivityEntityType.Project, false),
        ActivityEventType.ProjectUpdated => new(ActivityAction.Updated, ActivityEntityType.Project, false),
        ActivityEventType.ProjectDeleted => new(ActivityAction.Deleted, ActivityEntityType.Project, false),
        ActivityEventType.ProjectActivated => new(ActivityAction.Activated, ActivityEntityType.Project, false),
        ActivityEventType.ProjectDeactivated => new(ActivityAction.Deactivated, ActivityEntityType.Project, false),
        ActivityEventType.ProjectRestored => new(ActivityAction.Restored, ActivityEntityType.Project, false),
        ActivityEventType.ProjectOwnershipTransferred => new(ActivityAction.Updated, ActivityEntityType.Project, false),

        // Boards
        ActivityEventType.BoardCreated => new(ActivityAction.Created, ActivityEntityType.Board, false),
        ActivityEventType.BoardUpdated => new(ActivityAction.Updated, ActivityEntityType.Board, false),
        ActivityEventType.BoardDeleted => new(ActivityAction.Deleted, ActivityEntityType.Board, false),
        ActivityEventType.BoardActivated => new(ActivityAction.Activated, ActivityEntityType.Board, false),
        ActivityEventType.BoardDeactivated => new(ActivityAction.Deactivated, ActivityEntityType.Board, false),
        ActivityEventType.BoardRestored => new(ActivityAction.Restored, ActivityEntityType.Board, false),

        // Columns
        ActivityEventType.ColumnCreated => new(ActivityAction.Created, ActivityEntityType.Column, false),
        ActivityEventType.ColumnUpdated => new(ActivityAction.Updated, ActivityEntityType.Column, false),
        ActivityEventType.ColumnDeleted => new(ActivityAction.Deleted, ActivityEntityType.Column, false),
        ActivityEventType.ColumnActivated => new(ActivityAction.Activated, ActivityEntityType.Column, false),
        ActivityEventType.ColumnDeactivated => new(ActivityAction.Deactivated, ActivityEntityType.Column, false),
        ActivityEventType.ColumnRestored => new(ActivityAction.Restored, ActivityEntityType.Column, false),
        ActivityEventType.ColumnReordered => new(ActivityAction.Moved, ActivityEntityType.Column, false),

        // Statuses
        ActivityEventType.StatusCreated => new(ActivityAction.Created, ActivityEntityType.Status, false),
        ActivityEventType.StatusUpdated => new(ActivityAction.Updated, ActivityEntityType.Status, false),
        ActivityEventType.StatusDeleted => new(ActivityAction.Deleted, ActivityEntityType.Status, false),
        ActivityEventType.StatusActivated => new(ActivityAction.Activated, ActivityEntityType.Status, false),
        ActivityEventType.StatusDeactivated => new(ActivityAction.Deactivated, ActivityEntityType.Status, false),
        ActivityEventType.StatusRestored => new(ActivityAction.Restored, ActivityEntityType.Status, false),
        ActivityEventType.StatusReordered => new(ActivityAction.Moved, ActivityEntityType.Status, false),

        // Tasks
        ActivityEventType.TaskCreated => new(ActivityAction.Created, ActivityEntityType.Task, false),
        ActivityEventType.TaskUpdated => new(ActivityAction.Updated, ActivityEntityType.Task, true),
        ActivityEventType.TaskDeleted => new(ActivityAction.Deleted, ActivityEntityType.Task, true),
        ActivityEventType.TaskActivated => new(ActivityAction.Activated, ActivityEntityType.Task, false),
        ActivityEventType.TaskDeactivated => new(ActivityAction.Deactivated, ActivityEntityType.Task, false),
        ActivityEventType.TaskRestored => new(ActivityAction.Restored, ActivityEntityType.Task, false),
        ActivityEventType.TaskMoved => new(ActivityAction.Moved, ActivityEntityType.Task, true),
        ActivityEventType.TaskReordered => new(ActivityAction.Moved, ActivityEntityType.Task, false),
        ActivityEventType.TaskStatusChanged => new(ActivityAction.Updated, ActivityEntityType.Task, true),
        ActivityEventType.TaskAssigneeChanged => new(ActivityAction.Updated, ActivityEntityType.Task, true),
        ActivityEventType.TaskDueDateChanged => new(ActivityAction.Updated, ActivityEntityType.Task, true),

        // Task Comments
        ActivityEventType.TaskCommentCreated => new(ActivityAction.Created, ActivityEntityType.TaskComment, true),
        ActivityEventType.TaskCommentUpdated => new(ActivityAction.Updated, ActivityEntityType.TaskComment, true),
        ActivityEventType.TaskCommentDeleted => new(ActivityAction.Deleted, ActivityEntityType.TaskComment, true),

        // Task Replies
        ActivityEventType.TaskReplyCreated => new(ActivityAction.Created, ActivityEntityType.TaskReply, true),
        ActivityEventType.TaskReplyUpdated => new(ActivityAction.Updated, ActivityEntityType.TaskReply, true),
        ActivityEventType.TaskReplyDeleted => new(ActivityAction.Deleted, ActivityEntityType.TaskReply, true),

        // Project Memberships
        ActivityEventType.MembershipAdded => new(ActivityAction.Created, ActivityEntityType.ProjectMember, false),
        ActivityEventType.MembershipRoleChanged => new(ActivityAction.Updated, ActivityEntityType.ProjectMember, false),
        ActivityEventType.MembershipRemoved => new(ActivityAction.Deleted, ActivityEntityType.ProjectMember, false),
        ActivityEventType.MembershipActivated => new(ActivityAction.Activated, ActivityEntityType.ProjectMember, false),
        ActivityEventType.MembershipDeactivated => new(ActivityAction.Deactivated, ActivityEntityType.ProjectMember, false),
        _ => throw new ArgumentOutOfRangeException(nameof(eventType), eventType, "Activity event has no classification.")
    };
}
