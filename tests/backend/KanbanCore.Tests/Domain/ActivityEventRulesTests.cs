using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Tests.Domain;

public sealed class ActivityEventRulesTests
{
    [Theory]
    [InlineData(ActivityEntityType.UserAccount, 1, 99)]
    [InlineData(ActivityEntityType.Project, 100, 199)]
    [InlineData(ActivityEntityType.Board, 200, 299)]
    [InlineData(ActivityEntityType.Column, 300, 399)]
    [InlineData(ActivityEntityType.Status, 400, 499)]
    [InlineData(ActivityEntityType.Task, 500, 599)]
    [InlineData(ActivityEntityType.TaskComment, 600, 699)]
    [InlineData(ActivityEntityType.TaskReply, 700, 799)]
    [InlineData(ActivityEntityType.ProjectMember, 800, 899)]
    public void EventIds_StayWithinTheirReservedModuleRange(ActivityEntityType entityType, int firstId, int lastId)
    {
        var eventIds = Enum.GetValues<ActivityEventType>()
            .Where(eventType => ActivityEventRules.Classify(eventType).EntityType == entityType)
            .Select(eventType => (int)eventType)
            .ToArray();

        eventIds.Should().NotBeEmpty();
        eventIds.Should().OnlyContain(id => id >= firstId && id <= lastId);
    }

    [Fact]
    public void EventIds_AreUniqueAcrossAllModules()
    {
        Enum.GetValues<ActivityEventType>().Select(eventType => (int)eventType)
            .Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData(ActivityEventType.UserAccountCreated, ActivityAction.Created, ActivityEntityType.UserAccount)]
    [InlineData(ActivityEventType.UserAccountProfileUpdated, ActivityAction.Updated, ActivityEntityType.UserAccount)]
    [InlineData(ActivityEventType.UserAccountPasswordChanged, ActivityAction.Updated, ActivityEntityType.UserAccount)]
    [InlineData(ActivityEventType.UserAccountEmailVerified, ActivityAction.Updated, ActivityEntityType.UserAccount)]
    [InlineData(ActivityEventType.UserAccountActivated, ActivityAction.Activated, ActivityEntityType.UserAccount)]
    [InlineData(ActivityEventType.UserAccountDeactivated, ActivityAction.Deactivated, ActivityEntityType.UserAccount)]
    [InlineData(ActivityEventType.ProjectUpdated, ActivityAction.Updated, ActivityEntityType.Project)]
    [InlineData(ActivityEventType.UserAccountEmailChanged, ActivityAction.Updated, ActivityEntityType.UserAccount)]
    [InlineData(ActivityEventType.ProjectOwnershipTransferred, ActivityAction.Updated, ActivityEntityType.Project)]
    [InlineData(ActivityEventType.ProjectRestored, ActivityAction.Restored, ActivityEntityType.Project)]
    [InlineData(ActivityEventType.BoardCreated, ActivityAction.Created, ActivityEntityType.Board)]
    [InlineData(ActivityEventType.BoardRestored, ActivityAction.Restored, ActivityEntityType.Board)]
    [InlineData(ActivityEventType.ColumnDeleted, ActivityAction.Deleted, ActivityEntityType.Column)]
    [InlineData(ActivityEventType.ColumnReordered, ActivityAction.Moved, ActivityEntityType.Column)]
    [InlineData(ActivityEventType.StatusUpdated, ActivityAction.Updated, ActivityEntityType.Status)]
    [InlineData(ActivityEventType.StatusReordered, ActivityAction.Moved, ActivityEntityType.Status)]
    [InlineData(ActivityEventType.TaskStatusChanged, ActivityAction.Updated, ActivityEntityType.Task)]
    [InlineData(ActivityEventType.TaskAssigneeChanged, ActivityAction.Updated, ActivityEntityType.Task)]
    [InlineData(ActivityEventType.TaskDueDateChanged, ActivityAction.Updated, ActivityEntityType.Task)]
    [InlineData(ActivityEventType.TaskRestored, ActivityAction.Restored, ActivityEntityType.Task)]
    [InlineData(ActivityEventType.TaskCommentCreated, ActivityAction.Created, ActivityEntityType.TaskComment)]
    [InlineData(ActivityEventType.TaskCommentUpdated, ActivityAction.Updated, ActivityEntityType.TaskComment)]
    [InlineData(ActivityEventType.TaskCommentDeleted, ActivityAction.Deleted, ActivityEntityType.TaskComment)]
    [InlineData(ActivityEventType.TaskReplyCreated, ActivityAction.Created, ActivityEntityType.TaskReply)]
    [InlineData(ActivityEventType.TaskReplyUpdated, ActivityAction.Updated, ActivityEntityType.TaskReply)]
    [InlineData(ActivityEventType.TaskReplyDeleted, ActivityAction.Deleted, ActivityEntityType.TaskReply)]
    [InlineData(ActivityEventType.MembershipAdded, ActivityAction.Created, ActivityEntityType.ProjectMember)]
    [InlineData(ActivityEventType.MembershipRoleChanged, ActivityAction.Updated, ActivityEntityType.ProjectMember)]
    [InlineData(ActivityEventType.MembershipRemoved, ActivityAction.Deleted, ActivityEntityType.ProjectMember)]
    [InlineData(ActivityEventType.MembershipActivated, ActivityAction.Activated, ActivityEntityType.ProjectMember)]
    [InlineData(ActivityEventType.MembershipDeactivated, ActivityAction.Deactivated, ActivityEntityType.ProjectMember)]
    public void BusinessEvent_DeterminesGeneralActionAndAffectedEntity(
        ActivityEventType eventType, ActivityAction action, ActivityEntityType entityType)
    {
        var classification = ActivityEventRules.Classify(eventType);

        classification.Action.Should().Be(action);
        classification.EntityType.Should().Be(entityType);
    }

    [Theory]
    [InlineData(ActivityEventType.TaskCreated, false)]
    [InlineData(ActivityEventType.TaskReordered, false)]
    [InlineData(ActivityEventType.TaskUpdated, true)]
    [InlineData(ActivityEventType.TaskDeleted, true)]
    [InlineData(ActivityEventType.TaskActivated, false)]
    [InlineData(ActivityEventType.TaskDeactivated, false)]
    [InlineData(ActivityEventType.TaskRestored, false)]
    [InlineData(ActivityEventType.TaskMoved, true)]
    [InlineData(ActivityEventType.TaskStatusChanged, true)]
    [InlineData(ActivityEventType.TaskAssigneeChanged, true)]
    [InlineData(ActivityEventType.TaskDueDateChanged, true)]
    [InlineData(ActivityEventType.TaskCommentCreated, true)]
    [InlineData(ActivityEventType.TaskCommentUpdated, true)]
    [InlineData(ActivityEventType.TaskCommentDeleted, true)]
    [InlineData(ActivityEventType.TaskReplyCreated, true)]
    [InlineData(ActivityEventType.TaskReplyUpdated, true)]
    [InlineData(ActivityEventType.TaskReplyDeleted, true)]
    public void TaskHistory_HasExplicitSignificance(ActivityEventType eventType, bool significant)
    {
        ActivityEventRules.Classify(eventType).IsSignificantTaskActivity.Should().Be(significant);
    }

    [Fact]
    public void RoutineTaskEvents_OnlyIncludeExplicitlyRoutineTaskClassifications()
    {
        ActivityEventRules.RoutineTaskEventTypes.Should().BeEquivalentTo(new[] {
            ActivityEventType.TaskCreated, ActivityEventType.TaskActivated,
            ActivityEventType.TaskDeactivated, ActivityEventType.TaskRestored, ActivityEventType.TaskReordered });
        ActivityEventRules.RoutineTaskEventTypes.Should().NotContain((ActivityEventType)int.MaxValue);
    }

    [Theory]
    [InlineData(ActivityEventType.TaskCreated, ActivityEventType.TaskCommentCreated, ActivityAction.Created)]
    [InlineData(ActivityEventType.TaskCreated, ActivityEventType.TaskReplyCreated, ActivityAction.Created)]
    [InlineData(ActivityEventType.TaskReordered, ActivityEventType.TaskMoved, ActivityAction.Moved)]
    public void SameGeneralAction_CanHaveDifferentTaskSignificance(
        ActivityEventType routineEvent, ActivityEventType significantEvent, ActivityAction action)
    {
        var routine = ActivityEventRules.Classify(routineEvent);
        var significant = ActivityEventRules.Classify(significantEvent);

        routine.Action.Should().Be(action);
        significant.Action.Should().Be(action);
        routine.IsSignificantTaskActivity.Should().BeFalse();
        significant.IsSignificantTaskActivity.Should().BeTrue();
    }

    [Fact]
    public void EveryDefinedEvent_HasAClassificationAndCanConstructAnActivity()
    {
        var coveredEntities = new HashSet<ActivityEntityType>();
        foreach (var eventType in Enum.GetValues<ActivityEventType>())
        {
            var classification = ActivityEventRules.Classify(eventType);
            Enum.IsDefined(classification.Action).Should().BeTrue();
            Enum.IsDefined(classification.EntityType).Should().BeTrue();
            coveredEntities.Add(classification.EntityType);

            var project = Snapshot("Project");
            var board = Snapshot("Board");
            var task = Snapshot("Task");
            var entityType = classification.EntityType;
            var accountEvent = entityType == ActivityEntityType.UserAccount;
            var needsBoard = entityType is not (ActivityEntityType.UserAccount or ActivityEntityType.Project or ActivityEntityType.ProjectMember);
            var needsTask = entityType is ActivityEntityType.Task or ActivityEntityType.TaskComment or ActivityEntityType.TaskReply;
            var entity = entityType switch
            {
                ActivityEntityType.Project => project,
                ActivityEntityType.Board => board,
                ActivityEntityType.Task => task,
                ActivityEntityType.UserAccount or ActivityEntityType.ProjectMember => new ActivityEntitySnapshot("user-id"),
                _ => Snapshot("Entity")
            };

            var activity = new Activity(eventType, entity, null, DateTime.UtcNow,
                accountEvent ? null : project, needsBoard ? board : null, needsTask ? task : null);

            activity.EventType.Should().Be(eventType);
            activity.Action.Should().Be(classification.Action);
            activity.EntityType.Should().Be(entityType);
            activity.IsSignificantTaskActivity.Should().Be(classification.IsSignificantTaskActivity);
            activity.Scope.Should().Be(accountEvent ? ActivityScope.UserAccount : ActivityScope.Project);
            if (!needsTask)
                activity.IsSignificantTaskActivity.Should().BeFalse();
        }

        coveredEntities.Should().BeEquivalentTo(Enum.GetValues<ActivityEntityType>());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void UnknownEvent_IsRejectedInsteadOfBeingTreatedAsRoutine(int value)
    {
        var classify = () => ActivityEventRules.Classify((ActivityEventType)value);

        classify.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("eventType");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Completed, moved, restored, and deleted")]
    public void RoutineTaskCreation_RemainsRoutineRegardlessOfDescriptiveText(string? description)
    {
        var project = Snapshot("Project");
        var board = Snapshot("Board");
        var task = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Task", description);
        var activity = new Activity(ActivityEventType.TaskCreated, task, "creator", DateTime.UtcNow,
            project, board, task);

        activity.Action.Should().Be(ActivityAction.Created);
        activity.IsSignificantTaskActivity.Should().BeFalse();
    }

    private static ActivityEntitySnapshot Snapshot(string name) => new(Guid.NewGuid().ToString(), name);
}
