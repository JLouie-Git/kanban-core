using KanbanCore.Domain.Constants;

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
        public DateTime? DeactivatedAt { get; private set; }

        // Navigation
        public ICollection<ProjectMember> Members { get; private set; } = new List<ProjectMember>();

        // Concurrency Token
        public uint Version { get; private set; }

        private Project() { } // EF Core

        public Project(string name, string description, string ownerUserId, DateTime? startDate = null, DateTime? endDate = null)
        {
            ValidateProjectName(name);
            ValidateProjectDescription(description);

            if (string.IsNullOrWhiteSpace(ownerUserId))
                throw new ArgumentException("Project owner ID is required.", nameof(ownerUserId));

            ValidateDates(startDate, endDate);

            Id = Guid.NewGuid();
            Name = name;
            Description = description;
            OwnerUserId = ownerUserId;

            IsActive = true;

            StartDate = startDate;
            EndDate = endDate;

            CreatedAt = DateTime.UtcNow;
            UpdatedAt = DateTime.UtcNow;

            // Auto-add owner
            Members.Add(new ProjectMember(Id, ownerUserId, ProjectRoles.Owner));
        }

        public void UpdateInfo(string name, string description, DateTime? startDate, DateTime? endDate)
        {
            EnsureProjectIsActive();

            ValidateProjectName(name);
            ValidateProjectDescription(description);

            ValidateDates(startDate, endDate);

            Name = name;
            Description = description;

            StartDate = startDate;
            EndDate = endDate;
            Touch();
        }

        public void SetDates(DateTime? startDate, DateTime? endDate)
        {
            EnsureProjectIsActive();
            ValidateDates(startDate, endDate);

            StartDate = startDate;
            EndDate = endDate;
            Touch();
        }

        public void Deactivate()
        {
            if (!IsActive)
                return;

            IsActive = false;
            DeactivatedAt = DateTime.UtcNow;

            foreach (var member in Members.Where(m => m.UserId != OwnerUserId))
                member.Leave();

            Touch();
        }

        public void Activate()
        {
            if (IsActive)
                return;

            IsActive = true;
            DeactivatedAt = null;
            Touch();
        }

        public void AddMember(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
                throw new ArgumentException("User ID is required.", nameof(userId));

            var existing = Members.FirstOrDefault(m => m.UserId == userId);
            if (existing is null)
            {
                Members.Add(new ProjectMember(Id, userId, ProjectRoles.Member));
                return;
            }

            if (existing.IsActive)
                throw new InvalidOperationException("User is already an active member.");

            throw new InvalidOperationException(
                "User is an inactive former member. Use RejoinMember to reactivate.");
        }

        public void ChangeMemberRole(string targetUserId, string newRole)
        {
            if (string.IsNullOrWhiteSpace(targetUserId))
                throw new ArgumentException("Target user ID is required.", nameof(targetUserId));

            if (string.IsNullOrWhiteSpace(newRole))
                throw new ArgumentException("Role is required.", nameof(newRole));

            var normalizedRole = newRole.Trim();

            var member = Members.FirstOrDefault(m => m.UserId == targetUserId);
            if (member is null)
                throw new InvalidOperationException("Member not found in this project.");

            // disallow changing owner role if self is the owner.
            if (targetUserId == OwnerUserId)
                throw new InvalidOperationException("Cannot change role of the project owner.");

            if (string.Equals(normalizedRole, ProjectRoles.Owner, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Use TransferOwnership to assign project ownership.");

            member.ChangeRole(normalizedRole);
        }

        public void TransferOwnership(string targetUserId)
        {
            if (string.IsNullOrWhiteSpace(targetUserId))
                throw new ArgumentException("Target user ID is required.", nameof(targetUserId));

            if (targetUserId == OwnerUserId)
                throw new InvalidOperationException("Target user is already the project owner.");

            var currentOwnerId = OwnerUserId;
            var currentOwner = Members.FirstOrDefault(m => m.UserId == currentOwnerId);
            var newOwner = Members.FirstOrDefault(m => m.UserId == targetUserId);

            if (newOwner is null)
                throw new InvalidOperationException("Member not found in this project.");

            if (!newOwner.IsActive)
                throw new InvalidOperationException("Cannot transfer ownership to an inactive member.");

            if (currentOwner is not null && !currentOwner.IsActive)
                throw new InvalidOperationException("Cannot transfer ownership from an inactive owner.");

            var ownersToDemote = Members
                .Where(m =>
                    m.UserId != targetUserId &&
                    string.Equals(m.ProjectRole, ProjectRoles.Owner, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (ownersToDemote.Any(m => !m.IsActive))
                throw new InvalidOperationException("Cannot transfer ownership while an inactive member has the owner role.");

            OwnerUserId = targetUserId;
            foreach (var owner in ownersToDemote)
                owner.ChangeRole(ProjectRoles.Member);

            newOwner.ChangeRole(ProjectRoles.Owner);
            Touch();
        }

        public void TransferOwnershipAsAdmin(string targetUserId)
        {
            if (string.IsNullOrWhiteSpace(targetUserId))
                throw new ArgumentException("Target user ID is required.", nameof(targetUserId));

            if (targetUserId == OwnerUserId)
                throw new InvalidOperationException("Target user is already the project owner.");

            var newOwner = Members.FirstOrDefault(m => m.UserId == targetUserId);

            if (newOwner is null)
                throw new InvalidOperationException("Member not found in this project.");

            if (!newOwner.IsActive)
                throw new InvalidOperationException("Cannot transfer ownership to an inactive member.");

            var ownersToDemote = Members
                .Where(m =>
                    m.UserId != targetUserId &&
                    string.Equals(m.ProjectRole, ProjectRoles.Owner, StringComparison.OrdinalIgnoreCase))
                .ToList();

            OwnerUserId = targetUserId;
            foreach (var owner in ownersToDemote)
                owner.ChangeRoleForAdminRecovery(ProjectRoles.Member);

            newOwner.ChangeRole(ProjectRoles.Owner);
            Touch();
        }

        public void RemoveMember(string targetUserId)
        {
            if (string.IsNullOrWhiteSpace(targetUserId))
                throw new ArgumentException("Target user ID is required.", nameof(targetUserId));

            if (targetUserId == OwnerUserId)
                throw new InvalidOperationException("Cannot remove the project owner.");

            var member = Members.FirstOrDefault(m => m.UserId == targetUserId);
            if (member is null)
                throw new InvalidOperationException("User is not a member of this project.");

            if (!member.IsActive)
                return;

            member.Leave();
        }

        public void RejoinMember(string targetUserId)
        {
            if (string.IsNullOrWhiteSpace(targetUserId))
                throw new ArgumentException("Target user ID is required.", nameof(targetUserId));

            if (targetUserId == OwnerUserId)
                throw new InvalidOperationException("Owner cannot be rejoined as a member.");

            var member = Members.FirstOrDefault(m => m.UserId == targetUserId);
            if (member is null)
                throw new InvalidOperationException("User is not a member of this project.");

            if (member.IsActive)
                throw new InvalidOperationException("User is already an active member.");

            member.Rejoin();
        }

        private void Touch()
        {
            UpdatedAt = DateTime.UtcNow;
        }

        private void EnsureProjectIsActive()
        {
            if (!IsActive)
                throw new InvalidOperationException("Project is inactive.");
        }

        private void ValidateDates(DateTime? startDate, DateTime? endDate)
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

        private void ValidateProjectName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Project name is required.");

            if (name.Length > ProjectConstants.NameMaxLength)
                throw new ArgumentException($"Project name must be at most {ProjectConstants.NameMaxLength} characters.");
        }

        private void ValidateProjectDescription(string description)
        {
            if (string.IsNullOrWhiteSpace(description))
                throw new ArgumentException("Project description is required.");

            if (description.Length > ProjectConstants.DescriptionMaxLength)
                throw new ArgumentException($"Project description must be at most {ProjectConstants.DescriptionMaxLength} characters.");
        }
    }
}
