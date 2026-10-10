using KanbanCore.Domain.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Services;

namespace KanbanCore.Domain.Entities
{
    public class Status
    {
        public Guid Id { get; private set; }
        public Guid BoardId { get; private set; }
        public string Name { get; private set; } = default!;
        public string NormalizedName { get; private set; } = default!;
        public bool IsActive { get; private set; }
        public bool IsCompleted { get; private set; }

        public uint Version { get; private set; }

        public Board Board { get; private set; } = default!;
        public ICollection<TaskItem> TaskItems { get; private set; } = new List<TaskItem>();

        private Status() { }

        public Status(Guid boardId, string name, bool isCompleted = false)
        {
            DomainGuard.AgainstEmptyGuid(boardId, nameof(boardId), "Board ID is required.");
            ValidateName(name);

            Id = Guid.NewGuid();
            BoardId = boardId;
            Name = name;
            NormalizedName = NameNormalizer.Normalize(name);
            IsActive = true;
            IsCompleted = isCompleted;
        }

        public void Rename(string name)
        {
            ValidateName(name);
            Name = name;
            NormalizedName = NameNormalizer.Normalize(name);
        }

        public void SetActiveState(bool isActive) => IsActive = isActive;

        public void SetCompletionState(bool isCompleted) => IsCompleted = isCompleted;

        private static void ValidateName(string name)
        {
            DomainGuard.AgainstNullOrWhiteSpace(name, nameof(name), "Status name is required.");

            if (name.Length > StatusConstants.NameMaxLength)
                throw new ArgumentException($"Status name must be at most {StatusConstants.NameMaxLength} characters.");
        }
    }
}
