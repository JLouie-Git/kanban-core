namespace KanbanCore.Domain.Constants
{
    public static class ProjectConstants
    {
        public const int NameMaxLength = 128;
        public const int DescriptionMaxLength = 1024;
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
}
