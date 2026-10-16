using KanbanCore.Domain.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Enums;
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
        public StatusOutcome Outcome { get; private set; }
        public int Order { get; private set; } = 1;

        public uint Version { get; private set; }

        public Board Board { get; private set; } = default!;
        public ICollection<TaskItem> TaskItems { get; private set; } = new List<TaskItem>();

        private Status() { }

        public Status(Guid boardId, string name, StatusOutcome outcome = StatusOutcome.None)
        {
            DomainGuard.AgainstEmptyGuid(boardId, nameof(boardId), "Board ID is required.");
            ValidateName(name);
            StatusOutcomeRules.Validate(outcome);

            Id = Guid.NewGuid();
            BoardId = boardId;
            Name = name;
            NormalizedName = NameNormalizer.Normalize(name);
            IsActive = true;
            Outcome = outcome;
        }

        public void Rename(string name)
        {
            ValidateName(name);
            Name = name;
            NormalizedName = NameNormalizer.Normalize(name);
        }

        public void SetActiveState(bool isActive) => IsActive = isActive;

        public void SetOrder(int order)
        {
            if (order < 1)
                throw new ArgumentException("Order must be greater than or equal to 1.", nameof(order));

            Order = order;
        }

        public void SetOutcome(StatusOutcome outcome)
        {
            StatusOutcomeRules.Validate(outcome);
            Outcome = outcome;
        }

        private static void ValidateName(string name)
        {
            DomainGuard.AgainstNullOrWhiteSpace(name, nameof(name), "Status name is required.");

            if (name.Length > StatusConstants.NameMaxLength)
                throw new ArgumentException($"Status name must be at most {StatusConstants.NameMaxLength} characters.");
        }
    }
}
