namespace KanbanCore.Domain.Enums;

// Keep assigned values stable; add an explicit classification for every new event.
public enum ActivityEventType
{
    // User Accounts
    UserAccountCreated = 1,
    UserAccountProfileUpdated = 2,
    UserAccountPasswordChanged = 3,
    UserAccountEmailVerified = 4,
    UserAccountActivated = 5,
    UserAccountDeactivated = 6,
    UserAccountDeleted = 7,

    // Projects
    ProjectCreated = 8,
    ProjectUpdated = 9,
    ProjectDeleted = 10,
    ProjectActivated = 11,
    ProjectDeactivated = 12,
    ProjectRestored = 13,

    // Boards
    BoardCreated = 14,
    BoardUpdated = 15,
    BoardDeleted = 16,
    BoardActivated = 17,
    BoardDeactivated = 18,
    BoardRestored = 19,

    // Columns
    ColumnCreated = 20,
    ColumnUpdated = 21,
    ColumnDeleted = 22,
    ColumnActivated = 23,
    ColumnDeactivated = 24,
    ColumnRestored = 25,
    ColumnReordered = 26,

    // Statuses
    StatusCreated = 27,
    StatusUpdated = 28,
    StatusDeleted = 29,
    StatusActivated = 30,
    StatusDeactivated = 31,
    StatusRestored = 32,
    StatusReordered = 33,

    // Tasks
    TaskCreated = 34,
    TaskUpdated = 35,
    TaskDeleted = 36,
    TaskActivated = 37,
    TaskDeactivated = 38,
    TaskRestored = 39,
    TaskMoved = 40,
    TaskReordered = 41,
    TaskStatusChanged = 42,
    TaskAssigneeChanged = 43,
    TaskDueDateChanged = 44,

    // Task Comments
    TaskCommentCreated = 45,
    TaskCommentUpdated = 46,
    TaskCommentDeleted = 47,

    // Task Replies
    TaskReplyCreated = 48,
    TaskReplyUpdated = 49,
    TaskReplyDeleted = 50,

    // Project Memberships
    MembershipAdded = 51,
    MembershipRoleChanged = 52,
    MembershipRemoved = 53,
    MembershipActivated = 54,
    MembershipDeactivated = 55
}
