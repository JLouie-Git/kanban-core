using KanbanCore.Application.Common.Exceptions;

namespace KanbanCore.Application.Common.Constants
{
    public static class MemberStatusFilterConstants
    {
        public const string All = "all";
        public const string Active = "active";
        public const string Inactive = "inactive";
        public const string InvalidStatusMessage = "Member status filter must be all, active, or inactive.";

        public static bool? ToIsActiveFilter(string? status)
        {
            var requestedStatus = status?.Trim();

            if (string.IsNullOrEmpty(requestedStatus) ||
                string.Equals(requestedStatus, All, StringComparison.OrdinalIgnoreCase))
                return null;

            if (string.Equals(requestedStatus, Active, StringComparison.OrdinalIgnoreCase))
                return true;

            if (string.Equals(requestedStatus, Inactive, StringComparison.OrdinalIgnoreCase))
                return false;

            throw new InvalidInputException(InvalidStatusMessage);
        }
    }
}
