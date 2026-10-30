namespace KanbanCore.Domain.Constants;

// These are persisted history keys. Keep their values stable when renaming entity properties.
public static class ActivityFieldNames
{
    public static class Common
    {
        public const string IsActive = "IsActive";
    }

    public static class UserAccount
    {
        public const string DisplayName = "DisplayName";
        public const string PhoneNumber = "PhoneNumber";
        public const string UserName = "UserName";
        public const string Email = "Email";
        public const string EmailConfirmed = "EmailConfirmed";
    }

    public static class Project
    {
        public const string Name = "Name";
        public const string Description = "Description";
        public const string StartDate = "StartDate";
        public const string EndDate = "EndDate";
        public const string OwnerUserId = "OwnerUserId";
    }

    public static class Board
    {
        public const string Name = "Name";
        public const string Description = "Description";
        public const string StartDate = "StartDate";
        public const string EndDate = "EndDate";
    }

    public static class Column
    {
        public const string ColumnOrder = "ColumnOrder";
        public const string Name = "Name";
        public const string Order = "Order";
    }

    public static class Status
    {
        public const string StatusOrder = "StatusOrder";
        public const string Name = "Name";
        public const string Outcome = "Outcome";
        public const string Order = "Order";
    }

    public static class Task
    {
        public const string Title = "Title";
        public const string Description = "Description";
        public const string ColumnId = "ColumnId";
        public const string StatusId = "StatusId";
        public const string AssigneeUserId = "AssigneeUserId";
        public const string DueDate = "DueDate";
        public const string Outcome = "Outcome";
        public const string FinishedAt = "FinishedAt";
        public const string BoardFinishedAt = "BoardFinishedAt";
        public const string Order = "Order";
    }

    public static class TaskComment
    {
        public const string Content = "Content";
    }

    public static class TaskReply
    {
        public const string Content = "Content";
    }

    public static class ProjectMember
    {
        public const string ProjectRole = "ProjectRole";
    }
}
