using KanbanCore.Domain.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;

namespace KanbanCore.Domain.Entities
{
    public class TaskItem
    {
        public Guid Id { get; private set; }
        public Guid BoardId { get; private set; }
        public Guid ColumnId { get; private set; }
        public Guid StatusId { get; private set; }
        public string Title { get; private set; } = default!;
        public string NormalizedTitle { get; private set; } = default!;
        public string? Description { get; private set; }
        public string? AssigneeUserId { get; private set; }
        public int Order { get; private set; }
        public DateTime DueDate { get; private set; }
        public DateTime CreatedAt { get; private set; }
        public DateTime UpdatedAt { get; private set; }
        public DateTime? FinishedAt { get; private set; }
        public bool IsActive { get; private set; }

        public uint Version { get; private set; }

        public Board Board { get; private set; } = default!;
        public Column Column { get; private set; } = default!;
        public Status Status { get; private set; } = default!;

        private TaskItem() { }

        public TaskItem(
            Guid boardId,
            Guid columnId,
            Guid statusId,
            string title,
            int order,
            DateTime dueDate,
            string? description = null,
            string? assigneeUserId = null)
        {
            DomainGuard.AgainstEmptyGuid(boardId, nameof(boardId), "Board ID is required.");
            DomainGuard.AgainstEmptyGuid(columnId, nameof(columnId), "Column ID is required.");
            DomainGuard.AgainstEmptyGuid(statusId, nameof(statusId), "Status ID is required.");
            ValidateTitle(title);
            ValidateDescription(description);
            ValidateOrder(order);
            ValidateDueDate(dueDate);

            Id = Guid.NewGuid();
            BoardId = boardId;
            ColumnId = columnId;
            StatusId = statusId;
            Title = title;
            NormalizedTitle = NameNormalizer.Normalize(title);
            Description = description;
            AssigneeUserId = assigneeUserId;
            Order = order;
            DueDate = dueDate;
            CreatedAt = DateTime.UtcNow;
            UpdatedAt = DateTime.UtcNow;
            IsActive = true;
        }

        public void UpdateDetails(
            string title,
            string? description,
            string? assigneeUserId,
            Guid statusId,
            DateTime dueDate)
        {
            DomainGuard.AgainstEmptyGuid(statusId, nameof(statusId), "Status ID is required.");
            ValidateTitle(title);
            ValidateDescription(description);
            ValidateDueDate(dueDate);

            Title = title;
            NormalizedTitle = NameNormalizer.Normalize(title);
            Description = description;
            AssigneeUserId = assigneeUserId;
            StatusId = statusId;
            DueDate = dueDate;
            Touch();
        }

        public void Move(Guid columnId, Guid statusId, int order)
        {
            DomainGuard.AgainstEmptyGuid(columnId, nameof(columnId), "Column ID is required.");
            DomainGuard.AgainstEmptyGuid(statusId, nameof(statusId), "Status ID is required.");
            ValidateOrder(order);

            ColumnId = columnId;
            StatusId = statusId;
            Order = order;
            Touch();
        }

        public void SetOrder(int order)
        {
            ValidateOrder(order);

            if (Order == order)
                return;

            Order = order;
            Touch();
        }

        public void SetActiveState(bool isActive)
        {
            IsActive = isActive;
            Touch();
        }

        public void ApplyStatusOutcome(Status status, StatusOutcome previousOutcome)
        {
            if (status.Id != StatusId || status.BoardId != BoardId)
                throw new ArgumentException("Status must be the task's assigned board status.", nameof(status));

            DateTime? finishedAt;
            StatusOutcomeRules.Validate(previousOutcome);
            if (!status.Outcome.IsTerminal()) {
                finishedAt = null;
            } else if (previousOutcome == status.Outcome) {
                finishedAt = FinishedAt;
                // Reconcile a missing terminal timestamp when the task is active.
                if (IsActive && finishedAt is null)
                    finishedAt = DateTime.UtcNow;
            } else {
                finishedAt = DateTime.UtcNow;
            }

            if (FinishedAt == finishedAt)
                return;

            FinishedAt = finishedAt;
            Touch();
        }

        private void Touch()
        {
            UpdatedAt = DateTime.UtcNow;
        }

        private static void ValidateTitle(string title)
        {
            DomainGuard.AgainstNullOrWhiteSpace(title, nameof(title), "Task title is required.");

            if (title.Length > TaskConstants.TitleMaxLength)
                throw new ArgumentException($"Task title must be at most {TaskConstants.TitleMaxLength} characters.");
        }

        private static void ValidateDescription(string? description)
        {
            if (description is not null && description.Length > TaskConstants.DescriptionMaxLength)
                throw new ArgumentException($"Task description must be at most {TaskConstants.DescriptionMaxLength} characters.");
        }

        private static void ValidateDueDate(DateTime dueDate)
        {
            if (dueDate.Kind != DateTimeKind.Utc)
                throw new ArgumentException("DueDate must be UTC.", nameof(dueDate));
        }

        private static void ValidateOrder(int order)
        {
            if (order < 1)
                throw new ArgumentException("Task order must be greater than or equal to 1.", nameof(order));
        }
    }
}
