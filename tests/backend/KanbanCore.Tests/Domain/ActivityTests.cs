using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Tests.Domain;

public sealed class ActivityTests
{
    [Fact]
    public void TaskDeletion_PreservesIdentityInParentHistoryWithoutTaskContext()
    {
        var entity = Snapshot("Deleted title");
        var project = Snapshot("Project");
        var board = Snapshot("Board");
        var activity = new Activity(ActivityEventType.TaskDeleted, entity, "actor", DateTime.UtcNow,
            project, board);

        activity.Entity.Should().Be(entity);
        activity.BoardId.Should().Be(Guid.Parse(board.Id));
        activity.ProjectId.Should().Be(Guid.Parse(project.Id));
        activity.Task.Should().BeNull();
        activity.TaskId.Should().BeNull();
    }

    [Theory]
    [InlineData(ActivityEventType.TaskCommentCreated, false)]
    [InlineData(ActivityEventType.TaskReplyCreated, true)]
    public void InvalidParentCommentContext_IsRejected(ActivityEventType eventType, bool isReply)
    {
        var entity = new ActivityEntitySnapshot(Guid.NewGuid().ToString());
        var project = Snapshot("Project");
        var board = Snapshot("Board");
        var task = Snapshot("Task");
        var invalidParent = () => new Activity(eventType, entity, "actor", DateTime.UtcNow,
            project, board, task, parentCommentId: isReply ? Guid.Empty : Guid.NewGuid());
        invalidParent.Should().Throw<ArgumentException>();

        var selfParent = () => new Activity(ActivityEventType.TaskReplyCreated, entity, "actor", DateTime.UtcNow,
            project, board, task, parentCommentId: Guid.Parse(entity.Id));
        selfParent.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(ActivityEventType.ProjectDeleted, ActivityEntityType.Project)]
    [InlineData(ActivityEventType.MembershipRemoved, ActivityEntityType.ProjectMember)]
    [InlineData(ActivityEventType.BoardDeleted, ActivityEntityType.Board)]
    [InlineData(ActivityEventType.ColumnDeleted, ActivityEntityType.Column)]
    [InlineData(ActivityEventType.StatusDeleted, ActivityEntityType.Status)]
    [InlineData(ActivityEventType.TaskDeleted, ActivityEntityType.Task)]
    [InlineData(ActivityEventType.TaskCommentDeleted, ActivityEntityType.TaskComment)]
    [InlineData(ActivityEventType.TaskReplyDeleted, ActivityEntityType.TaskReply)]
    public void ProjectActivity_PreservesRequiredHierarchyWithoutLiveEntities(ActivityEventType eventType, ActivityEntityType type)
    {
        var project = Snapshot("Project", "Project description");
        var board = Snapshot("Board", "Board description");
        var task = Snapshot("Task", "Task description");
        var needsBoard = type is not (ActivityEntityType.Project or ActivityEntityType.ProjectMember);
        var needsTask = type is ActivityEntityType.Task or ActivityEntityType.TaskComment or ActivityEntityType.TaskReply;
        var entity = type switch
        {
            ActivityEntityType.Project => project,
            ActivityEntityType.Board => board,
            ActivityEntityType.Task => task,
            ActivityEntityType.ProjectMember => new ActivityEntitySnapshot("member-user-id"),
            _ => Snapshot("Affected entity")
        };

        var activity = new Activity(eventType, entity, "deleted-account-id",
            DateTime.UtcNow, project, needsBoard ? board : null, needsTask ? task : null);

        activity.Id.Should().NotBeEmpty();
        activity.Scope.Should().Be(ActivityScope.Project);
        activity.Action.Should().Be(ActivityAction.Deleted);
        activity.EventType.Should().Be(eventType);
        activity.EntityType.Should().Be(type);
        activity.EntityId.Should().Be(entity.Id);
        activity.Entity.Should().Be(entity);
        activity.ProjectId.Should().Be(Guid.Parse(project.Id));
        activity.BoardId.Should().Be(needsBoard ? Guid.Parse(board.Id) : null);
        activity.TaskId.Should().Be(needsTask ? Guid.Parse(task.Id) : null);
        activity.Project.Should().Be(project);
        activity.Board.Should().Be(needsBoard ? board : null);
        activity.Task.Should().Be(needsTask ? task : null);
        activity.ActorUserId.Should().Be("deleted-account-id");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("missing-user-id")]
    public void AccountActivity_DoesNotRequireAnActorAccountOrProjectHierarchy(string? actorUserId)
    {
        var occurredAt = DateTime.UtcNow;
        var activity = new Activity(ActivityEventType.UserAccountDeactivated,
            new ActivityEntitySnapshot("subject-user-id"), actorUserId, occurredAt);

        activity.Scope.Should().Be(ActivityScope.UserAccount);
        activity.ActorUserId.Should().Be(actorUserId);
        activity.EntityId.Should().Be("subject-user-id");
        activity.OccurredAt.Should().Be(occurredAt);
        activity.ProjectId.Should().BeNull();
        activity.BoardId.Should().BeNull();
        activity.TaskId.Should().BeNull();
        activity.FieldChanges.Should().BeEmpty();
    }

    [Fact]
    public void SystemProjectActivity_PreservesSnapshotsAndFieldValuesAfterRenaming()
    {
        var project = new Project("Original project", "Original description", "owner");
        var snapshot = new ActivityEntitySnapshot(project.Id.ToString(), project.Name, project.Description);
        var board = Snapshot("Board");
        var task = Snapshot("Task", "Original task description");
        var oldStatus = new Status(Guid.Parse(board.Id), "In progress");
        var newStatus = new Status(Guid.Parse(board.Id), "Done");
        var change = new ActivityFieldChange("StatusId", oldStatus.Id.ToString(), newStatus.Id.ToString(),
            oldStatus.Name, newStatus.Name);
        var changes = new List<ActivityFieldChange> { change };
        var activity = new Activity(ActivityEventType.TaskStatusChanged, task,
            null, DateTime.UtcNow, snapshot, board, task, changes);

        project.UpdateInfo("Renamed project", "Changed description", null, null);
        oldStatus.Rename("Renamed old status");
        newStatus.Rename("Renamed new status");
        changes.Clear();

        activity.ActorUserId.Should().BeNull();
        activity.IsSignificantTaskActivity.Should().BeTrue();
        activity.Entity.Name.Should().Be("Task");
        activity.Entity.Description.Should().Be("Original task description");
        activity.Project!.Name.Should().Be("Original project");
        activity.Project.Description.Should().Be("Original description");
        activity.FieldChanges.Should().ContainSingle().Which.Should().Be(change);
        change.OldValue.Should().Be(oldStatus.Id.ToString());
        change.NewValue.Should().Be(newStatus.Id.ToString());
        change.OldValueLabel.Should().Be("In progress");
        change.NewValueLabel.Should().Be("Done");
        var mutate = () => ((IList<ActivityFieldChange>)activity.FieldChanges).Clear();
        mutate.Should().Throw<NotSupportedException>();
    }

    [Theory]
    [InlineData(ActivityEventType.ProjectDeleted, false, false, false)]
    [InlineData(ActivityEventType.BoardDeleted, true, false, false)]
    [InlineData(ActivityEventType.TaskUpdated, true, true, false)]
    [InlineData(ActivityEventType.TaskCommentDeleted, true, false, true)]
    [InlineData(ActivityEventType.TaskReplyDeleted, true, true, false)]
    [InlineData(ActivityEventType.TaskReplyDeleted, true, false, true)]
    [InlineData(ActivityEventType.ColumnDeleted, true, true, true)]
    [InlineData(ActivityEventType.StatusDeleted, true, false, false)]
    [InlineData(ActivityEventType.MembershipRemoved, true, true, false)]
    [InlineData(ActivityEventType.UserAccountDeleted, true, false, false)]
    [InlineData(ActivityEventType.UserAccountDeleted, false, true, false)]
    [InlineData(ActivityEventType.UserAccountDeleted, false, false, true)]
    public void IncompleteOrUnrelatedHierarchy_IsRejected(
        ActivityEventType eventType, bool hasProject, bool hasBoard, bool hasTask)
    {
        var act = () => new Activity(eventType, Snapshot("Entity"), null,
            DateTime.UtcNow, hasProject ? Snapshot("Project") : null,
            hasBoard ? Snapshot("Board") : null, hasTask ? Snapshot("Task") : null);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void MismatchedTargetIdOrSnapshot_IsRejected()
    {
        var project = Snapshot("Project", "Description");
        var wrongId = () => new Activity(ActivityEventType.ProjectDeleted,
            Snapshot("Project"), null, DateTime.UtcNow, project);
        var wrongName = () => new Activity(ActivityEventType.ProjectDeleted,
            new ActivityEntitySnapshot(project.Id, "Different name", project.Description),
            null, DateTime.UtcNow, project);
        var wrongDescription = () => new Activity(ActivityEventType.ProjectDeleted,
            new ActivityEntitySnapshot(project.Id, project.Name, "Different description"),
            null, DateTime.UtcNow, project);

        wrongId.Should().Throw<ArgumentException>();
        wrongName.Should().Throw<ArgumentException>();
        wrongDescription.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("not-a-guid", "Project")]
    [InlineData("00000000-0000-0000-0000-000000000000", "Project")]
    [InlineData("00000000-0000-0000-0000-000000000001", null)]
    public void InvalidContextSnapshot_IsRejected(string id, string? name)
    {
        var snapshot = new ActivityEntitySnapshot(id, name);
        var act = () => new Activity(ActivityEventType.ProjectCreated,
            snapshot, null, DateTime.UtcNow, snapshot);

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t")]
    public void BlankActorId_IsRejected(string actorId)
    {
        var act = () => AccountActivity(actorUserId: actorId);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void UndefinedEventNullEntityAndInvalidTimestamps_AreRejected()
    {
        var invalidEvent = () => AccountActivity(eventType: (ActivityEventType)0);
        var nullEntity = () => new Activity(ActivityEventType.UserAccountCreated,
            null!, null, DateTime.UtcNow);
        invalidEvent.Should().Throw<ArgumentOutOfRangeException>();
        nullEntity.Should().Throw<ArgumentNullException>();

        foreach (var timestamp in new[] { default(DateTime), DateTime.Now, DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified) })
        {
            var act = () => new Activity(ActivityEventType.UserAccountCreated,
                new ActivityEntitySnapshot("user-id"), null, timestamp);
            act.Should().Throw<ArgumentException>();
        }
    }

    [Fact]
    public void DuplicateAndNullFieldChanges_AreRejected()
    {
        var duplicate = () => AccountActivity(changes: new[]
        {
            new ActivityFieldChange("IsActive", "true", "false"),
            new ActivityFieldChange("isActive", "false", "true")
        });
        var nullChange = () => AccountActivity(changes: new ActivityFieldChange[] { null! });

        duplicate.Should().Throw<ArgumentException>();
        nullChange.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t")]
    public void EmptySnapshotIdAndFieldName_AreRejected(string? value)
    {
        var snapshot = () => new ActivityEntitySnapshot(value!);
        var change = () => new ActivityFieldChange(value!, "old", "new");
        snapshot.Should().Throw<ArgumentException>();
        change.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void FieldChanges_PreserveNullEmptyAndUntrimmedValuesAndRejectNoChange()
    {
        new ActivityFieldChange("Description", null, "").NewValue.Should().BeEmpty();
        new ActivityFieldChange("Description", " old ", null).OldValue.Should().Be(" old ");
        new ActivityFieldChange("StatusId", "id", "id", "Old name", "New name")
            .NewValueLabel.Should().Be("New name");
        var unchanged = () => new ActivityFieldChange("Description", "same", "same");
        var bothNull = () => new ActivityFieldChange("Description", null, null);
        unchanged.Should().Throw<ArgumentException>();
        bothNull.Should().Throw<ArgumentException>();
    }

    private static ActivityEntitySnapshot Snapshot(string name, string? description = null)
        => new(Guid.NewGuid().ToString(), name, description);

    private static Activity AccountActivity(
        ActivityEventType eventType = ActivityEventType.UserAccountProfileUpdated,
        string? actorUserId = null,
        IReadOnlyCollection<ActivityFieldChange>? changes = null)
        => new(eventType, new ActivityEntitySnapshot("user-id"),
            actorUserId, DateTime.UtcNow, fieldChanges: changes);
}
