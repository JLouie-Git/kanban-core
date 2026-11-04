using KanbanCore.Domain.Common;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Domain.Entities;

/// <summary>An immutable historical event. IDs and snapshots are not live entity relationships.</summary>
public sealed class Activity
{
    public Guid Id { get; }
    public ActivityScope Scope { get; }
    public ActivityEventType EventType { get; }
    public ActivityAction Action { get; }
    public bool IsSignificantTaskActivity { get; }
    public ActivityEntityType EntityType { get; }
    public ActivityEntitySnapshot Entity { get; }
    public string EntityId { get; }
    // Null identifies a system action. Retain non-null IDs even when the user no longer exists.
    // Resolve actor display names from current account information during retrieval.
    public string? ActorUserId { get; }
    public DateTime OccurredAt { get; }
    public ActivityEntitySnapshot? Project { get; }
    public ActivityEntitySnapshot? Board { get; }
    public ActivityEntitySnapshot? Task { get; }
    public Guid? ProjectId { get; }
    public Guid? BoardId { get; }
    public Guid? TaskId { get; }
    // Historical root comment ID for replies; no live relationship or comment content.
    public Guid? ParentCommentId { get; }
    public IReadOnlyList<ActivityFieldChange> FieldChanges { get; }

    private Activity()
    {
        Entity = null!;
        EntityId = null!;
        FieldChanges = null!;
    }

    public Activity(
        ActivityEventType eventType,
        ActivityEntitySnapshot entity,
        string? actorUserId,
        DateTime occurredAt,
        ActivityEntitySnapshot? project = null,
        ActivityEntitySnapshot? board = null,
        ActivityEntitySnapshot? task = null,
        IReadOnlyCollection<ActivityFieldChange>? fieldChanges = null,
        Guid? id = null,
        Guid? parentCommentId = null)
    {
        var classification = ActivityEventRules.Classify(eventType);
        var entityType = classification.EntityType;

        ArgumentNullException.ThrowIfNull(entity);

        if (id == Guid.Empty)
            throw new ArgumentException("Activity ID cannot be empty.", nameof(id));

        if (actorUserId is not null)
            DomainGuard.AgainstNullOrWhiteSpace(actorUserId, nameof(actorUserId), "Actor user ID cannot be blank.");

        if (occurredAt == default || occurredAt.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Activity timestamp must be a non-default UTC value.", nameof(occurredAt));

        ValidateContext(eventType, entityType, entity, project, board, task);

        if (parentCommentId.HasValue) {
            if (entityType != ActivityEntityType.TaskReply || parentCommentId == Guid.Empty)
                throw new ArgumentException("Parent comment context requires a reply and a non-empty comment ID.", nameof(parentCommentId));
            if (parentCommentId == Guid.Parse(entity.Id))
                throw new ArgumentException("A reply cannot be its own parent comment.", nameof(parentCommentId));
        }

        var changes = fieldChanges?.ToArray() ?? Array.Empty<ActivityFieldChange>();
        var fieldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var change in changes)
        {
            if (change is null || !fieldNames.Add(change.FieldName))
                throw new ArgumentException("Field changes must be non-null and have unique field names.", nameof(fieldChanges));
        }

        Id = id ?? Guid.NewGuid();
        if (entityType == ActivityEntityType.UserAccount)
            Scope = ActivityScope.UserAccount;
        else
            Scope = ActivityScope.Project;

        EventType = eventType;
        Action = classification.Action;
        IsSignificantTaskActivity = classification.IsSignificantTaskActivity;
        EntityType = entityType;
        Entity = entity;
        EntityId = entity.Id;
        ActorUserId = actorUserId;
        OccurredAt = occurredAt;
        Project = project;
        Board = board;
        Task = task;
        ProjectId = GetContextId(project);
        BoardId = GetContextId(board);
        TaskId = GetContextId(task);
        ParentCommentId = parentCommentId;
        FieldChanges = Array.AsReadOnly(changes);
    }

    private static void ValidateContext(
        ActivityEventType eventType,
        ActivityEntityType entityType,
        ActivityEntitySnapshot entity,
        ActivityEntitySnapshot? project,
        ActivityEntitySnapshot? board,
        ActivityEntitySnapshot? task)
    {
        if (entityType == ActivityEntityType.UserAccount) {
            if (project is not null || board is not null || task is not null)
                throw new ArgumentException("User account activity cannot contain project, board, or task context.");

            return;
        }

        if (project is null)
            throw new ArgumentException("Project-scoped activity requires project context.", nameof(project));

        // Memberships use the user's string ID within a project, rather than a separate GUID.
        if (entityType != ActivityEntityType.ProjectMember &&
            (!Guid.TryParse(entity.Id, out var entityId) || entityId == Guid.Empty))
            throw new ArgumentException("Affected entity must have a non-empty GUID.", nameof(entity));

        var requiresBoard = entityType is ActivityEntityType.Board 
            or ActivityEntityType.Column
            or ActivityEntityType.Status 
            or ActivityEntityType.Task 
            or ActivityEntityType.TaskComment 
            or ActivityEntityType.TaskReply;
        
        var requiresTask = entityType is ActivityEntityType.Task 
            or ActivityEntityType.TaskComment 
            or ActivityEntityType.TaskReply;

        // Permanent deletion survives at the board level. 
        // Existing task-scoped snapshots remain valid for historical data.
        // New deletion workflows omit task context.
        if (eventType == ActivityEventType.TaskDeleted && task is null)
            requiresTask = false;

        if ((board is not null) != requiresBoard || (task is not null) != requiresTask)
            throw new ArgumentException("Hierarchy context must match the affected entity level.");

        ValidateContextSnapshot(project, nameof(project));

        if (board is not null)
            ValidateContextSnapshot(board, nameof(board));

        if (task is not null)
            ValidateContextSnapshot(task, nameof(task));

        var entityContext = entityType switch {
            ActivityEntityType.Project => project,
            ActivityEntityType.Board => board,
            ActivityEntityType.Task => task,
            _ => null
        };

        if (entityContext is not null)
            EnsureMatchingContext(entity, entityContext);
    }

    private static void ValidateContextSnapshot(ActivityEntitySnapshot snapshot, string paramName)
    {
        if (!Guid.TryParse(snapshot.Id, out var id) || id == Guid.Empty)
            throw new ArgumentException("Context must have a non-empty GUID ID.", paramName);
        
        DomainGuard.AgainstNullOrWhiteSpace(snapshot.Name, paramName, "Context must preserve the historical entity name.");
    }

    private static void EnsureMatchingContext(ActivityEntitySnapshot entity, ActivityEntitySnapshot context)
    {
        // Compare parsed GUIDs so equivalent ID formats are accepted.
        if (Guid.Parse(entity.Id) != Guid.Parse(context.Id))
            throw new ArgumentException("Affected entity ID must match its hierarchy context.", nameof(entity));

        if (entity.Name != context.Name || entity.Description != context.Description)
            throw new ArgumentException("Affected entity and matching context must use the same historical snapshot.", nameof(entity));
    }

    private static Guid? GetContextId(ActivityEntitySnapshot? snapshot)
    {
        if (snapshot is null)
            return null;
        return Guid.Parse(snapshot.Id);
    }
}
