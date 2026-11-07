using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Common;
using KanbanCore.Domain.Services;

namespace KanbanCore.Domain.Entities
{
    public class Project
    {
        public Guid Id { get; private set; }
        public string Name { get; private set; } = default!;
        public string NormalizedName { get; private set; } = default!;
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
        public ICollection<Board> Boards { get; private set; } = new List<Board>();

        // Concurrency Token
        public uint Version { get; private set; }

        private Project() { } // EF Core

        public Project(string name, string description, string ownerUserId, DateTime? startDate = null, DateTime? endDate = null)
        {
            ValidateProjectName(name);
            ValidateProjectDescription(description);

            DomainGuard.AgainstNullOrWhiteSpace(ownerUserId, nameof(ownerUserId), "Project owner ID is required.");

            ValidateDateRange(startDate, endDate);

            Id = Guid.NewGuid();
            Name = name;
            NormalizedName = NameNormalizer.Normalize(name);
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

        public static void ValidateDateRange(DateTime? startDate, DateTime? endDate)
        {
            DomainGuard.ValidateUtcDateRange(startDate, endDate);
        }

        public void UpdateInfo(string name, string description, DateTime? startDate, DateTime? endDate)
        {
            EnsureProjectIsActive();

            ValidateProjectName(name);
            ValidateProjectDescription(description);

            ValidateDateRange(startDate, endDate);

            Name = name;
            NormalizedName = NameNormalizer.Normalize(name);
            Description = description;

            StartDate = startDate;
            EndDate = endDate;
            Touch();
        }

        public void SetDates(DateTime? startDate, DateTime? endDate)
        {
            EnsureProjectIsActive();
            ValidateDateRange(startDate, endDate);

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
            DomainGuard.AgainstNullOrWhiteSpace(userId, nameof(userId), "User ID is required.");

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
            DomainGuard.AgainstNullOrWhiteSpace(targetUserId, nameof(targetUserId), "Target user ID is required.");
            DomainGuard.AgainstNullOrWhiteSpace(newRole, nameof(newRole), "Role is required.");

            var normalizedRole = newRole.Trim();

            var member = GetRequiredMember(targetUserId, "Member not found in this project.");

            // Ownership changes must use the transfer workflow.
            if (targetUserId == OwnerUserId)
                throw new InvalidOperationException("Cannot change role of the project owner.");

            if (string.Equals(normalizedRole, ProjectRoles.Owner, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Use TransferOwnership to assign project ownership.");

            member.ChangeRole(normalizedRole);
        }

        public void TransferOwnership(string targetUserId, bool deactivateDemotedOwners = false)
        {
            var allowInactiveTargetMember = !IsActive;
            var (newOwner, ownersToDemote) = PrepareOwnershipTransfer(
                targetUserId,
                allowInactiveTargetMember);

            EnsureOwnerMembershipsCanBeDemoted(ownersToDemote);

            ApplyOwnershipTransfer(
                targetUserId,
                newOwner,
                ownersToDemote,
                allowInactiveOwnerDemotion: false,
                reactivateInactiveTargetMember: allowInactiveTargetMember,
                allowInactiveTargetRoleChange: false);

            if (deactivateDemotedOwners || !IsActive)
                DeactivateDemotedOwners(ownersToDemote);
        }

        public void TransferOwnershipAsAdmin(string targetUserId, bool deactivateDemotedOwners = false)
        {
            var (newOwner, ownersToDemote) = PrepareAdminOwnershipTransfer(targetUserId);

            ApplyOwnershipTransfer(
                targetUserId,
                newOwner,
                ownersToDemote,
                allowInactiveOwnerDemotion: true,
                reactivateInactiveTargetMember: true,
                allowInactiveTargetRoleChange: !IsActive);

            if (deactivateDemotedOwners || !IsActive)
                DeactivateDemotedOwners(ownersToDemote);
        }

        public void RemoveMember(string targetUserId)
        {
            DomainGuard.AgainstNullOrWhiteSpace(targetUserId, nameof(targetUserId), "Target user ID is required.");

            if (targetUserId == OwnerUserId)
                throw new InvalidOperationException("Cannot remove the project owner.");

            var member = GetRequiredMember(targetUserId, "User is not a member of this project.");

            if (!member.IsActive)
                return;

            member.Leave();
        }

        public void RejoinMember(string targetUserId)
        {
            DomainGuard.AgainstNullOrWhiteSpace(targetUserId, nameof(targetUserId), "Target user ID is required.");

            if (targetUserId == OwnerUserId)
                throw new InvalidOperationException("Owner cannot be rejoined as a member.");

            var member = GetRequiredMember(targetUserId, "User is not a member of this project.");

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

        private (ProjectMember NewOwner, List<ProjectMember> OwnersToDemote) PrepareOwnershipTransfer(
            string targetUserId,
            bool allowInactiveTargetMember)
        {
            DomainGuard.AgainstNullOrWhiteSpace(targetUserId, nameof(targetUserId), "Target user ID is required.");

            if (targetUserId == OwnerUserId)
                throw new InvalidOperationException("Target user is already the project owner.");

            var newOwner = GetRequiredMember(targetUserId, "Member not found in this project.");

            if (!allowInactiveTargetMember && !newOwner.IsActive)
                throw new InvalidOperationException("Cannot transfer ownership to an inactive member.");

            return (newOwner, GetOwnersToDemote(targetUserId));
        }

        private (ProjectMember NewOwner, List<ProjectMember> OwnersToDemote) PrepareAdminOwnershipTransfer(
            string targetUserId)
        {
            DomainGuard.AgainstNullOrWhiteSpace(targetUserId, nameof(targetUserId), "Target user ID is required.");

            if (targetUserId == OwnerUserId)
                throw new InvalidOperationException("Target user is already the project owner.");

            var newOwner = Members.FirstOrDefault(m => m.UserId == targetUserId);
            if (newOwner is null)
            {
                newOwner = new ProjectMember(Id, targetUserId, ProjectRoles.Member);
                Members.Add(newOwner);
            }

            return (newOwner, GetOwnersToDemote(targetUserId));
        }

        private List<ProjectMember> GetOwnersToDemote(string targetUserId)
        {
            return Members
                .Where(m =>
                    m.UserId != targetUserId &&
                    string.Equals(m.ProjectRole, ProjectRoles.Owner, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        private void EnsureOwnerMembershipsCanBeDemoted(IReadOnlyCollection<ProjectMember> ownersToDemote)
        {
            if (ownersToDemote.Any(m => m.UserId == OwnerUserId && !m.IsActive))
                throw new InvalidOperationException("Cannot transfer ownership from an inactive owner.");

            if (ownersToDemote.Any(m => !m.IsActive))
                throw new InvalidOperationException("Cannot transfer ownership while an inactive member has the owner role.");
        }

        private void ApplyOwnershipTransfer(
            string targetUserId,
            ProjectMember newOwner,
            IReadOnlyCollection<ProjectMember> ownersToDemote,
            bool allowInactiveOwnerDemotion,
            bool reactivateInactiveTargetMember,
            bool allowInactiveTargetRoleChange)
        {
            OwnerUserId = targetUserId;

            foreach (var owner in ownersToDemote)
            {
                if (allowInactiveOwnerDemotion)
                    owner.ChangeRoleForAdminRecovery(ProjectRoles.Member);
                else
                    owner.ChangeRole(ProjectRoles.Member);
            }

            if (reactivateInactiveTargetMember && !newOwner.IsActive)
                newOwner.Rejoin();

            if (allowInactiveTargetRoleChange && !newOwner.IsActive)
                newOwner.ChangeRoleForAdminRecovery(ProjectRoles.Owner);
            else
                newOwner.ChangeRole(ProjectRoles.Owner);

            Touch();
        }

        private static void DeactivateDemotedOwners(IReadOnlyCollection<ProjectMember> ownersToDemote)
        {
            foreach (var owner in ownersToDemote.Where(m => m.IsActive))
            {
                owner.Leave();
            }
        }

        private ProjectMember GetRequiredMember(string userId, string notFoundMessage)
        {
            return Members.FirstOrDefault(m => m.UserId == userId)
                ?? throw new InvalidOperationException(notFoundMessage);
        }

        private void ValidateProjectName(string name)
        {
            DomainGuard.AgainstNullOrWhiteSpace(name, nameof(name), "Project name is required.");

            if (name.Length > ProjectConstants.NameMaxLength)
                throw new ArgumentException($"Project name must be at most {ProjectConstants.NameMaxLength} characters.");
        }

        private void ValidateProjectDescription(string description)
        {
            DomainGuard.AgainstNullOrWhiteSpace(description, nameof(description), "Project description is required.");

            if (description.Length > ProjectConstants.DescriptionMaxLength)
                throw new ArgumentException($"Project description must be at most {ProjectConstants.DescriptionMaxLength} characters.");
        }

    }
}
