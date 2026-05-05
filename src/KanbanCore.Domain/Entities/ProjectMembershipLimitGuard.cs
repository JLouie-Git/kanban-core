namespace KanbanCore.Domain.Entities
{
    public class ProjectMembershipLimitGuard
    {
        public string UserId { get; private set; } = default!;
        public DateTime UpdatedAt { get; private set; }

        private ProjectMembershipLimitGuard() { } // EF Core

        public ProjectMembershipLimitGuard(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
                throw new ArgumentException("User ID is required.", nameof(userId));

            UserId = userId;
            UpdatedAt = DateTime.UtcNow;
        }

        public void Touch()
        {
            UpdatedAt = DateTime.UtcNow;
        }
    }
}
