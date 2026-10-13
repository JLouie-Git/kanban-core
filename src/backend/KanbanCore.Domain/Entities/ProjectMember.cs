namespace KanbanCore.Domain.Entities
{
    using KanbanCore.Domain.Common;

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
            DomainGuard.AgainstEmptyGuid(projectId, nameof(projectId), "Project ID is required.");

            DomainGuard.AgainstNullOrWhiteSpace(userId, nameof(userId), "User ID is required.");
            DomainGuard.AgainstNullOrWhiteSpace(projectRole, nameof(projectRole), "Project Role is required.");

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

        private void SetRole(string newRole)
        {
            DomainGuard.AgainstNullOrWhiteSpace(newRole, nameof(newRole), "Project Role is required.");

            ProjectRole = newRole.Trim();
        }
    }
}
