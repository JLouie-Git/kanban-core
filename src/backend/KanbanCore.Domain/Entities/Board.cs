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
        public DateTime? FinishedAt { get; private set; }
        public bool IsFinished => FinishedAt.HasValue;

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

        public Column AddColumn(string name)
        {
            var hasColumns = Columns.Count > 0;
            var nextOrder = 1;

            if (hasColumns)
            {
                var highestOrder = Columns.Max(c => c.Order);
                nextOrder = highestOrder + 1;
            }

            var column = new Column(Id, name, nextOrder);
            Columns.Add(column);

            return column;
        }

        public Status AddStatus(string name, StatusOutcome outcome = StatusOutcome.None)
        {
            var nextOrder = 1;
            if (Statuses.Count > 0)
                nextOrder = Statuses.Max(existing => existing.Order) + 1;

            var status = new Status(Id, name, outcome);
            status.SetOrder(nextOrder);
            Statuses.Add(status);

            return status;
        }

        public void ReevaluateFinishedState(IReadOnlyCollection<StatusOutcome> activeTaskOutcomes)
        {
            var isFinished = activeTaskOutcomes.Count > 0 && activeTaskOutcomes.All(outcome => outcome.IsTerminal());
            DateTime? finishedAt;
            if (isFinished) {
                finishedAt = FinishedAt ?? DateTime.UtcNow;
            } else {
                finishedAt = null;
            }
            if (FinishedAt == finishedAt)
                return;

            FinishedAt = finishedAt;
            Touch();
        }

        public BoardStatus GetStatus()
        {
            var isFinished = TaskItems.Any(task => task.IsActive) &&
                TaskItems.Where(task => task.IsActive).All(task => task.Status.Outcome.IsTerminal());

            if (isFinished)
                return BoardStatus.Finished;

            return BoardStatusCalculator.Calculate(StartDate, EndDate);
        }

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
