namespace KanbanCore.Domain.Entities
{
    public class Project
    {
        public Guid Id { get; private set; }
        public string Name { get; private set; } = default!;
        public string Description { get; private set; } = default!;
        public string OwnerUserId { get; private set; } = default!;
        public bool IsActive { get; private set; }
        public DateTime? StartDate { get; private set; }
        public DateTime? EndDate { get; private set; }
        public DateTime CreatedAt { get; private set; }
        public DateTime UpdatedAt { get; private set; }

        // Navigation
        public ICollection<ProjectMember> Members { get; private set; } = new List<ProjectMember>();

        private Project() { } // EF Core

        public Project(string name, string description, string ownerUserId, DateTime? startDate = null, DateTime? endDate = null)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Project name is required.", nameof(name));

            if (string.IsNullOrWhiteSpace(description))
                throw new ArgumentException("Project description is required.", nameof(description));

            if (string.IsNullOrWhiteSpace(ownerUserId))
                throw new ArgumentException("Project owner ID is required.", nameof(ownerUserId));

            Id = Guid.NewGuid();
            Name = name.Trim();
            Description = description.Trim();
            OwnerUserId = ownerUserId.Trim();

            StartDate = startDate;
            EndDate = endDate;

            CreatedAt = DateTime.UtcNow;
            UpdatedAt = DateTime.UtcNow;
        }

        public void UpdateInfo(string? name = null, string? description = null)
        {
            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(description))
                return;

            if (!string.IsNullOrWhiteSpace(name))
                Name = name.Trim();

            if (!string.IsNullOrWhiteSpace(description))
                Description = description.Trim();

            Touch();
        }

        public void SetDates(DateTime? startDate = null, DateTime? endDate = null)
        {
            if (!startDate.HasValue && endDate.HasValue)
                throw new ArgumentException("StartDate cannot be empty.");

            if (startDate.HasValue && endDate.HasValue && endDate.Value < startDate.Value)
                throw new ArgumentException("EndDate cannot be earlier than StartData.");

            StartDate = startDate;
            EndDate = endDate;
            Touch();
        }

        public void Deactivate()
        {
            if (!IsActive) 
                return;

            IsActive = false;
            Touch();
        }

        public void Activate()
        {
            if (IsActive)
                return;

            IsActive = true;
            Touch();
        }

        public void AddMember(string userId, string role)
        {
            if (string.IsNullOrWhiteSpace(userId))
                throw new ArgumentException("User ID is required.", nameof(userId));

            if (string.IsNullOrWhiteSpace(role))
                throw new ArgumentException("Role is required.", nameof(role));

            var existing = Members.FirstOrDefault(m => m.UserId == userId);
            if (existing is null)
            {
                Members.Add(new ProjectMember(Id, userId.Trim(), role.Trim()));
                Touch();
                return;
            }


            if (!existing.IsActive)
            {
                existing.Rejoin();
                existing.ChangeRole(role.Trim());
                Touch();
                return;
            }

            if (string.Equals(existing.ProjectRole, role.Trim(), StringComparison.Ordinal))
                return;

            existing.ChangeRole(role.Trim());
            Touch();
        }

        public void ChangeMemberRole(string actingUserId, string targetUserId, string newRole)
        {
            EnsureOwner(actingUserId);

            if (string.IsNullOrWhiteSpace(targetUserId))
                throw new ArgumentException("Target user ID is required.", nameof(targetUserId));

            var member = Members.FirstOrDefault(m => m.UserId == targetUserId);
            if (member is null)
                throw new InvalidOperationException("Member not found in this project.");

            // disallow changing owner role if self is the owner.
            if (targetUserId == OwnerUserId)
                throw new InvalidOperationException("Cannot change role of the project owner.");

            member.ChangeRole(newRole);
            Touch();
        }

        public void RemoveMember(string actingUserId, string targetUserId)
        {
            EnsureOwner(actingUserId);

            if (targetUserId == OwnerUserId)
                throw new InvalidOperationException("Cannot remove the project owner.");

            var member = Members.FirstOrDefault(m => m.UserId == targetUserId);
            if (member is null)
                return;

            member.Leave();
            Touch();
        }

        private void EnsureOwner(string actingUserId)
        {
            if (string.IsNullOrWhiteSpace(actingUserId))
                throw new ArgumentException("Acting user ID is required.", nameof(actingUserId));

            if (!string.Equals(OwnerUserId, actingUserId.Trim(), StringComparison.Ordinal))
                throw new UnauthorizedAccessException("Only the project owner can perform this action.");
        }

        private void Touch()
        {
            UpdatedAt = DateTime.UtcNow;
        }
    }
}
