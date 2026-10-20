namespace KanbanCore.Domain.Constants
{
    public static class ProjectConstants
    {
        public const int NameMaxLength = 128;
        public const int DescriptionMaxLength = 1024;
    }

    public static class ProjectRoles
    {
        public const string Owner = "Owner";
        public const string Admin = "Admin";
        public const string Member = "Member";
    }

    public static class BoardConstants
    {
        public const int NameMaxLength = 100;
        public const int DescriptionMaxLength = 2048;
    }

    public static class ColumnConstants
    {
        public const int NameMaxLength = 25;
    }

    public static class StatusConstants
    {
        public const int NameMaxLength = 25;
    }

    public static class TaskConstants
    {
        public const int TitleMaxLength = 50;
        public const int DescriptionMaxLength = 5000;
    }

    public static class TaskCommentConstants
    {
        public const int ContentMaxLength = 4000;
        public const int AuthorUserIdMaxLength = 512;
    }
}
