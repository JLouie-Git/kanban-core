namespace KanbanCore.Domain.Entities
{
    public class ProjectMember
    {
        public Guid ProjectId { get; private set; }
        public string UserId { get; private set; } = default!;
        public string ProjectRole { get; private set; } = default!;
        public bool IsActive { get; private set; }
        public DateTime JoinedAt { get; private set; }
        public DateTime? LeftAt { get; private set; }

        // Navigation
        public Project Project { get; private set; } = default!;

        private ProjectMember() { } // EF Core

        public ProjectMember(Guid projectId, string userId, string projectRole)
        {
            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (string.IsNullOrWhiteSpace(userId))
                throw new ArgumentException("User ID is required.", nameof(userId));

            if (string.IsNullOrWhiteSpace(projectRole))
                throw new ArgumentException("Project Role is required.", nameof(projectRole));

            ProjectId = projectId;
            UserId = userId;
            ProjectRole = projectRole.Trim();

            IsActive = true;
            JoinedAt = DateTime.UtcNow;
            LeftAt = null;
        }

        public void ChangeRole(string newRole)
        {
            if (!IsActive)
                throw new InvalidOperationException("Cannot change role of inactive member.");

            SetRole(newRole);
        }

        internal void ChangeRoleForAdminRecovery(string newRole)
        {
            SetRole(newRole);
        }

        private void SetRole(string newRole)
        {
            if (string.IsNullOrWhiteSpace(newRole))
                throw new ArgumentException("Project Role is required.", nameof(newRole));

            ProjectRole = newRole.Trim();
        }

        public void Leave()
        {
            if (!IsActive)
                return;

            IsActive = false;
            LeftAt = DateTime.UtcNow;
        }

        public void Rejoin()
        {
            if (IsActive) return;

            IsActive = true;
            LeftAt = null;
        }
    }
}
