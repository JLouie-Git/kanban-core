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

        public static void ValidateUtcDateRange(DateTime? startDate, DateTime? endDate)
        {
            if (!startDate.HasValue && endDate.HasValue)
                throw new ArgumentException("StartDate cannot be empty.");

            if (startDate.HasValue && startDate.Value.Kind != DateTimeKind.Utc)
                throw new ArgumentException("StartDate must be UTC.");

            if (endDate.HasValue && endDate.Value.Kind != DateTimeKind.Utc)
                throw new ArgumentException("EndDate must be UTC.");

            if (startDate.HasValue && endDate.HasValue && endDate.Value < startDate.Value)
                throw new ArgumentException("EndDate cannot be earlier than StartDate.");

        }

        public static void ValidateUtcDateRangeByDate(DateTime? startDate, DateTime? endDate)
        {
            if (!startDate.HasValue && endDate.HasValue)
                throw new ArgumentException("StartDate cannot be empty.");

            if (startDate.HasValue && startDate.Value.Kind != DateTimeKind.Utc)
                throw new ArgumentException("StartDate must be UTC.");

            if (endDate.HasValue && endDate.Value.Kind != DateTimeKind.Utc)
                throw new ArgumentException("EndDate must be UTC.");

            if (startDate.HasValue && endDate.HasValue && endDate.Value.Date < startDate.Value.Date)
                throw new ArgumentException("EndDate cannot be earlier than StartDate.");
        }
    }
}
