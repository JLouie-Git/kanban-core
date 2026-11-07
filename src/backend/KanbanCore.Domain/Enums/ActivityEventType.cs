namespace KanbanCore.Domain.Enums;

// Keep assigned values stable; add an explicit classification for every new event.
public enum ActivityEventType
{
    // User Accounts (1-99)
    UserAccountCreated = 1,
    UserAccountProfileUpdated = 2,
    UserAccountPasswordChanged = 3,
    UserAccountEmailVerified = 4,
    UserAccountActivated = 5,
    UserAccountDeactivated = 6,
    UserAccountDeleted = 7,
    UserAccountEmailChanged = 8,

    // Projects (100-199)
    ProjectCreated = 100,
    ProjectUpdated = 101,
    ProjectDeleted = 102,
    ProjectActivated = 103,
    ProjectDeactivated = 104,
    ProjectRestored = 105,
    ProjectOwnershipTransferred = 106,

    // Boards (200-299)
    BoardCreated = 200,
    BoardUpdated = 201,
    BoardDeleted = 202,
    BoardActivated = 203,
    BoardDeactivated = 204,
    BoardRestored = 205,

    // Columns (300-399)
    ColumnCreated = 300,
    ColumnUpdated = 301,
    ColumnDeleted = 302,
    ColumnActivated = 303,
    ColumnDeactivated = 304,
    ColumnRestored = 305,
    ColumnReordered = 306,

    // Statuses (400-499)
    StatusCreated = 400,
    StatusUpdated = 401,
    StatusDeleted = 402,
    StatusActivated = 403,
    StatusDeactivated = 404,
    StatusRestored = 405,
    StatusReordered = 406,

    // Tasks (500-599)
    TaskCreated = 500,
    TaskUpdated = 501,
    TaskDeleted = 502,
    TaskActivated = 503,
    TaskDeactivated = 504,
    TaskRestored = 505,
    TaskMoved = 506,
    TaskReordered = 507,
    TaskStatusChanged = 508,
    TaskAssigneeChanged = 509,
    TaskDueDateChanged = 510,

    // Task Comments (600-699)
    TaskCommentCreated = 600,
    TaskCommentUpdated = 601,
    TaskCommentDeleted = 602,

    // Task Replies (700-799)
    TaskReplyCreated = 700,
    TaskReplyUpdated = 701,
    TaskReplyDeleted = 702,

    // Project Memberships (800-899)
    MembershipAdded = 800,
    MembershipRoleChanged = 801,
    MembershipRemoved = 802,
    MembershipActivated = 803,
    MembershipDeactivated = 804
}
