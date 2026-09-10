using Microsoft.AspNetCore.Identity;

namespace KanbanCore.Infrastructure.Identity
{
    public class ApplicationUser : IdentityUser
    {
        public const int DisplayNameMaxLength = 50;

        public string? DisplayName { get; private set; }
        public bool IsActive { get; private set; } = true;
        public int LockoutLevel { get; set; }

        public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; private set; } = DateTime.UtcNow;

        public DateTime? DeactivatedAt { get; private set;  }

        public void SetDisplayName(string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException("Display name is required", nameof(displayName));

            if (displayName.Length > DisplayNameMaxLength)
                throw new ArgumentException($"Display name must not exceed {DisplayNameMaxLength} characters.", nameof(displayName));

            DisplayName = displayName;
            Touch();
        }

        public void Deactivate()
        {
            if (!IsActive)
                return;

            IsActive = false;
            DeactivatedAt = DateTime.UtcNow;
            Touch();
        }

        public void Reactivate()
        {
            if (IsActive)
                return;

            IsActive = true;
            DeactivatedAt = null;
            Touch();
        }

        public void MarkUpdated()
        {
            Touch();
        }

        private void Touch()
        {
            UpdatedAt = DateTime.UtcNow;
        }
    }
}
