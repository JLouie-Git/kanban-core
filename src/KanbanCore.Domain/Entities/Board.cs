using KanbanCore.Domain.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;

namespace KanbanCore.Domain.Entities
{
    public class Board
    {
        public Guid Id { get; private set; }
        public Guid ProjectId { get; private set; }
        public string Name { get; private set; } = default!;
        public string NormalizedName { get; private set; } = default!;
        public string? Description { get; private set; } = default!;
        public DateTime? StartDate { get; private set; }
        public DateTime? EndDate { get; private set; }
        public bool IsActive { get; private set; }
        public DateTime CreatedAt { get; private set; }
        public DateTime UpdatedAt { get; private set; }
        public DateTime? DeactivatedAt { get; private set; }

        // Concurrency Token
        public uint Version { get; private set; }

        // Navigation
        public Project Project { get; private set; } = default!;
        public ICollection<Column> Columns { get; private set; } = new List<Column>();
        public ICollection<Status> Statuses { get; private set; } = new List<Status>();
        public ICollection<TaskItem> TaskItems { get; private set; } = new List<TaskItem>();

        // EF Core
        private Board() { }

        public Board(
            Guid projectId,
            string name, 
            string? description = null, 
            DateTime? startDate = null,
            DateTime? endDate = null )
        {
            DomainGuard.AgainstEmptyGuid(
                projectId,
                nameof(projectId),
                "Project ID is required."
            );

            ValidateBoardName(name);
            ValidateBoardDescription(description);
            DomainGuard.ValidateUtcDateRangeByDate(startDate, endDate);

            Id = Guid.NewGuid();
            ProjectId = projectId;

            Name = name;
            NormalizedName = NameNormalizer.Normalize(name);
            Description = description;

            IsActive = true;

            StartDate = startDate;
            EndDate = endDate;

            CreatedAt = DateTime.UtcNow; 
            UpdatedAt = DateTime.UtcNow;
        }

        public void UpdateInfo(
            string name,
            string? description,
            DateTime? startDate,
            DateTime? endDate)
        {
            EnsureBoardIsActive();

            ValidateBoardName(name);
            ValidateBoardDescription(description);
            DomainGuard.ValidateUtcDateRangeByDate(startDate, endDate);

            Name = name;
            NormalizedName = NameNormalizer.Normalize(name);
            Description = description;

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

        public Column AddColumn(string name, int order)
        {
            if (order < 1)
                throw new ArgumentException("Column order must be greater than or equal to 1.", nameof(order));

            var column = new Column(Id, name, order);
            var orderedColumns = Columns
                .OrderBy(c => c.Order)
                .ThenBy(c => c.Id)
                .ToList();

            var insertionIndex = Math.Min(order, orderedColumns.Count + 1) - 1;
            orderedColumns.Insert(insertionIndex, column);

            for (var i = 0; i < orderedColumns.Count; i++)
                orderedColumns[i].SetOrder(i + 1);

            Columns.Add(column);
            Touch();

            return column;
        }

        public BoardStatus GetStatus()
            => BoardStatusCalculator.Calculate(StartDate, EndDate);

        private void Touch()
        {
            UpdatedAt = DateTime.UtcNow;
        }

        private void ValidateBoardName(string name)
        {
            DomainGuard.AgainstNullOrWhiteSpace(
                name,
                nameof(name),
                "Board name is required."
            );

            if (name.Length > BoardConstants.NameMaxLength)
                throw new ArgumentException($"Board name must be at most {BoardConstants.NameMaxLength} characters.");
        }

        private void ValidateBoardDescription(string? description)
        {
            if (description is not null && description.Length > BoardConstants.DescriptionMaxLength)
                throw new ArgumentException($"Board description must be at most {BoardConstants.DescriptionMaxLength} characters.");
        }

        private void EnsureBoardIsActive()
        {
            if (!IsActive)
                throw new InvalidOperationException("Board is inactive");
        }
    }
}
