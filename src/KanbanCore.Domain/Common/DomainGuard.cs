namespace KanbanCore.Domain.Common
{
    internal static class DomainGuard
    {
        public static void AgainstEmptyGuid(Guid value, string paramName, string message)
        {
            if (value == Guid.Empty)
                throw new ArgumentException(message, paramName);
        }

        public static void AgainstNullOrWhiteSpace(string? value, string paramName, string message)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException(message, paramName);
        }
    }
}
