using KanbanCore.Domain.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Services;

namespace KanbanCore.Domain.Entities
{
    public class Column
    {
        public Guid Id { get; private set; }
        public Guid BoardId { get; private set; }
        public string Name { get; private set; } = default!;
        public string NormalizedName { get; private set; } = default!;
        public int Order { get; private set; }
        public bool IsActive { get; private set; }

        public uint Version { get; private set; }

        public Board Board { get; private set; } = default!;
        public ICollection<TaskItem> TaskItems { get; private set; } = new List<TaskItem>();

        private Column() { }

        public Column(Guid boardId, string name, int order)
        {
            DomainGuard.AgainstEmptyGuid(boardId, nameof(boardId), "Board ID is required.");
            ValidateName(name);

            Id = Guid.NewGuid();
            BoardId = boardId;
            Name = name;
            NormalizedName = NameNormalizer.Normalize(name);
            Order = order;
            IsActive = true;
        }

        public void Rename(string name)
        {
            ValidateName(name);
            Name = name;
            NormalizedName = NameNormalizer.Normalize(name);
        }

        public void SetOrder(int order)
        {
            Order = order;
        }

        public void SetActiveState(bool isActive) => IsActive = isActive;

        private static void ValidateName(string name)
        {
            DomainGuard.AgainstNullOrWhiteSpace(name, nameof(name), "Column name is required.");

            if (name.Length > ColumnConstants.NameMaxLength)
                throw new ArgumentException($"Column name must be at most {ColumnConstants.NameMaxLength} characters.");
        }
    }
}
