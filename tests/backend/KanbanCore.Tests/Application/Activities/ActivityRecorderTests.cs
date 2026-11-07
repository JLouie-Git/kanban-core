using FluentAssertions;
using KanbanCore.Application;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Persistence;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.Infrastructure;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace KanbanCore.Tests.Application.Activities;

public sealed class ActivityRecorderTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);
    private readonly List<Activity> _stagedActivities = [];
    private readonly Mock<IActivityRepository> _repository = new(MockBehavior.Strict);

    [Fact]
    public void OwnershipTransfer_RetainsOnlyOwnerReferencesAndProjectContext()
    {
        var project = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Project");
        CreateRecorder().Record(new(ActivityEventType.ProjectOwnershipTransferred, project, "admin",
            Project: project, FieldChanges: [
                new(ActivityFieldNames.Project.OwnerUserId, "previous-owner", "new-owner"),
                new(ActivityFieldNames.Project.Name, "Old", "New"),
                new(ActivityFieldNames.ProjectMember.ProjectRole, "Owner", "Member")]));

        var activity = _stagedActivities.Should().ContainSingle().Subject;
        activity.ActorUserId.Should().Be("admin");
        activity.Project.Should().Be(project);
        activity.FieldChanges.Should().Equal(
            new ActivityFieldChange(ActivityFieldNames.Project.OwnerUserId, "previous-owner", "new-owner"));
        activity.IsSignificantTaskActivity.Should().BeFalse();
    }

    [Fact]
    public void WorkflowRecording_UsesSystemActorAndPreservesHistoricalNamesWithoutTimestampOnlyEvents()
    {
        var previous = new TaskWorkflowState(Guid.NewGuid(), "Task", Guid.NewGuid(), "Project", Guid.NewGuid(), "Board",
            Guid.NewGuid(), "Tasks", Guid.NewGuid(), "Open", StatusOutcome.None, null, null);
        var timestampOnly = previous with { FinishedAt = Now.UtcDateTime, BoardFinishedAt = Now.UtcDateTime };
        var recorder = CreateRecorder();
        TaskWorkflowActivity.Record(recorder, previous, timestampOnly, null, Guid.NewGuid()).Should().BeFalse();
        _stagedActivities.Should().BeEmpty();

        var automated = timestampOnly with { StatusId = Guid.NewGuid(), StatusName = "Done", Outcome = StatusOutcome.Completed };
        TaskWorkflowActivity.Record(recorder, previous, automated, null, Guid.NewGuid()).Should().BeTrue();
        var activity = _stagedActivities.Should().ContainSingle().Subject;
        activity.ActorUserId.Should().BeNull();
        var status = activity.FieldChanges.Single(change => change.FieldName == "StatusId");
        status.OldValueLabel.Should().Be("Open");
        status.NewValueLabel.Should().Be("Done");
        activity.FieldChanges.Select(change => change.FieldName)
            .Should().BeEquivalentTo("StatusId", "Outcome", "FinishedAt", "BoardFinishedAt");
    }

    [Theory]
    [InlineData("stable-deleted-user-id")]
    [InlineData(null)]
    public void Record_UsesStableActorAndUtcClockWithoutAccountLookup(string? actor)
    {
        var recorder = CreateRecorder();
        recorder.Record(new(ActivityEventType.UserAccountPasswordChanged,
            new("subject", "Account name", "Sensitive account metadata"), actor));
        var activity = _stagedActivities.Last();

        activity.ActorUserId.Should().Be(actor);
        activity.OccurredAt.Should().Be(Now.UtcDateTime);
        activity.OccurredAt.Kind.Should().Be(DateTimeKind.Utc);
        activity.Entity.Should().Be(new ActivityEntitySnapshot("subject"));
        activity.FieldChanges.Should().BeEmpty();
        _repository.Verify(repository => repository.Add(activity), Times.Once);
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    public void Record_FiltersUnchangedAndIrrelevantFieldsAndPreservesExactValues()
    {
        var request = TaskRequest(ActivityEventType.TaskUpdated) with
        {
            FieldChanges = [
                new(ActivityFieldNames.Task.Title, "Old", "New"),
                new(ActivityFieldNames.Task.Description, null, ""),
                new(ActivityFieldNames.Task.DueDate, "same", "same"),
                new(ActivityFieldNames.Task.StatusId, "same-id", "same-id", "Old label", "Renamed label"),
                new("UpdatedAt", "old", "new"),
                new(ActivityFieldNames.UserAccount.Email, "old", "new")]
        };

        CreateRecorder().Record(request);
        var activity = _stagedActivities.Last();

        activity.FieldChanges.Should().Equal(new ActivityFieldChange("Title", "Old", "New"),
            new ActivityFieldChange("Description", null, ""));
        activity.Project.Should().Be(request.Project);
        activity.Board.Should().Be(request.Board);
        activity.Task.Should().Be(request.Task);
    }

    [Fact]
    public void Record_RetainsChangedReferenceIdsAndHistoricalLabels()
    {
        CreateRecorder().Record(TaskRequest(ActivityEventType.TaskStatusChanged) with
        {
            FieldChanges = [new(ActivityFieldNames.Task.StatusId, "old-id", "new-id", "Open", "Done"),
                new(ActivityFieldNames.Task.Title, "Old", "New")]
        });
        var activity = _stagedActivities.Last();

        activity.FieldChanges.Should().Equal(new ActivityFieldChange("StatusId", "old-id", "new-id", "Open", "Done"),
            new ActivityFieldChange("Title", "Old", "New"));
        activity.IsSignificantTaskActivity.Should().BeTrue();
    }

    [Theory]
    [InlineData(ActivityEventType.TaskActivated, ActivityFieldNames.Common.IsActive)]
    [InlineData(ActivityEventType.TaskDeactivated, ActivityFieldNames.Common.IsActive)]
    [InlineData(ActivityEventType.TaskRestored, ActivityFieldNames.Common.IsActive)]
    [InlineData(ActivityEventType.TaskReordered, ActivityFieldNames.Task.Order)]
    [InlineData(ActivityEventType.TaskDeleted, null)]
    public void Record_KeepsActiveStateAndReorderingChangesSeparate(ActivityEventType eventType, string? expectedField)
    {
        CreateRecorder().Record(TaskRequest(eventType) with
        {
            FieldChanges = [
                new(ActivityFieldNames.Common.IsActive, "false", "true"),
                new(ActivityFieldNames.Task.Order, "1", "2"),
                new(ActivityFieldNames.Task.Title, "Old", "New"),
                new("Password", "old-secret", "new-secret")]
        });
        var activity = _stagedActivities.Last();

        if (expectedField is null)
            activity.FieldChanges.Should().BeEmpty();
        else
            activity.FieldChanges.Should().ContainSingle().Which.FieldName.Should().Be(expectedField);
    }

    [Theory]
    [InlineData("Password")]
    [InlineData("PasswordHash")]
    [InlineData("OTP")]
    [InlineData("OtpCode")]
    [InlineData("AccessToken")]
    [InlineData("RefreshToken")]
    [InlineData("SecurityStamp")]
    [InlineData("AuthenticatorKey")]
    [InlineData("RecoveryCodes")]
    [InlineData("ActorDisplayName")]
    [InlineData("password")]
    [InlineData("UnknownAuthenticationSecret")]
    public void Record_ExcludesUnapprovedFieldsIncludingValuesAndLabels(string field)
    {
        foreach (var eventType in new[] { ActivityEventType.UserAccountProfileUpdated, ActivityEventType.UserAccountPasswordChanged })
        {
            CreateRecorder().Record(new(eventType, new("subject"), "actor",
                FieldChanges: [new(field, "old-secret", "new-secret", "old-secret-label", "new-secret-label")]));
            var activity = _stagedActivities.Last();

            activity.FieldChanges.Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData(ActivityEventType.UserAccountEmailVerified, ActivityFieldNames.UserAccount.EmailConfirmed, ActivityFieldNames.ProjectMember.ProjectRole)]
    [InlineData(ActivityEventType.ProjectUpdated, ActivityFieldNames.Project.OwnerUserId, ActivityFieldNames.UserAccount.Email)]
    [InlineData(ActivityEventType.BoardCreated, ActivityFieldNames.Board.StartDate, ActivityFieldNames.Project.OwnerUserId)]
    [InlineData(ActivityEventType.ColumnUpdated, ActivityFieldNames.Column.Name, ActivityFieldNames.Status.Outcome)]
    [InlineData(ActivityEventType.ColumnReordered, ActivityFieldNames.Column.Order, ActivityFieldNames.Column.Name)]
    [InlineData(ActivityEventType.StatusUpdated, ActivityFieldNames.Status.Outcome, ActivityFieldNames.Task.Title)]
    [InlineData(ActivityEventType.StatusReordered, ActivityFieldNames.Status.Order, ActivityFieldNames.Status.Outcome)]
    [InlineData(ActivityEventType.TaskStatusChanged, ActivityFieldNames.Task.StatusId, ActivityFieldNames.Task.Order)]
    [InlineData(ActivityEventType.MembershipRoleChanged, ActivityFieldNames.ProjectMember.ProjectRole, ActivityFieldNames.Project.Name)]
    public void Record_OnlyRetainsFieldsRelevantToTheModule(ActivityEventType eventType, string allowedField, string unrelatedField)
    {
        var entityType = ActivityEventRules.Classify(eventType).EntityType;
        var project = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Project");
        var board = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Board");
        var task = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Task");
        var entity = entityType switch
        {
            ActivityEntityType.Project => project,
            ActivityEntityType.Board => board,
            ActivityEntityType.Task => task,
            _ => new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Subject")
        };
        var needsProject = entityType != ActivityEntityType.UserAccount;
        var needsBoard = entityType != ActivityEntityType.UserAccount &&
            entityType != ActivityEntityType.Project && entityType != ActivityEntityType.ProjectMember;
        var needsTask = entityType == ActivityEntityType.Task ||
            entityType == ActivityEntityType.TaskComment || entityType == ActivityEntityType.TaskReply;
        var request = new RecordActivityRequest(eventType, entity, "actor",
            needsProject ? project : null, needsBoard ? board : null, needsTask ? task : null,
            [new(allowedField, "old", "new"), new(unrelatedField, "old", "new"), new("Token", "old-secret", "new-secret")]);

        CreateRecorder().Record(request);
        var activity = _stagedActivities.Last();

        activity.FieldChanges.Should().ContainSingle().Which.FieldName.Should().Be(allowedField);
    }

    [Fact]
    public void Record_ProfileChangesDescribeSubjectWithoutSnapshottingActor()
    {
        CreateRecorder().Record(new(ActivityEventType.UserAccountProfileUpdated, new("subject"), "actor",
            FieldChanges: [new(ActivityFieldNames.UserAccount.DisplayName, "Old subject name", "New subject name")]));
        var activity = _stagedActivities.Last();

        activity.ActorUserId.Should().Be("actor");
        activity.Entity.Name.Should().BeNull();
        activity.FieldChanges.Should().ContainSingle().Which.FieldName.Should().Be("DisplayName");
    }

    [Fact]
    public void Record_BulkCallerGetsIndependentRecordsPerEntity()
    {
        var recorder = CreateRecorder();
        recorder.Record(TaskRequest(ActivityEventType.TaskDeactivated));
        recorder.Record(TaskRequest(ActivityEventType.TaskDeactivated));
        _stagedActivities.Should().HaveCount(2);
        var first = _stagedActivities[0];
        var second = _stagedActivities[1];

        first.Id.Should().NotBe(second.Id);
        first.EntityId.Should().NotBe(second.EntityId);
        _repository.Verify(repository => repository.Add(It.IsAny<Activity>()), Times.Exactly(2));
    }

    [Fact]
    public void Record_InvalidContextUnknownEventAndDuplicateChangesAreNotStaged()
    {
        var recorder = new ActivityRecorder(_repository.Object, new FixedClock());
        var missingContext = () => recorder.Record(TaskRequest(ActivityEventType.TaskUpdated) with { Project = null });
        var unknownEvent = () => recorder.Record(TaskRequest((ActivityEventType)int.MaxValue));
        var duplicateField = () => recorder.Record(TaskRequest(ActivityEventType.TaskUpdated) with
        {
            FieldChanges = [new(ActivityFieldNames.Task.Title, "a", "b"), new(ActivityFieldNames.Task.Title, "b", "c")]
        });

        missingContext.Should().Throw<ArgumentException>();
        unknownEvent.Should().Throw<ArgumentOutOfRangeException>();
        duplicateField.Should().Throw<ArgumentException>();
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    public void DependencyInjection_ResolvesRecorderWithSharedBusinessContextAndCallerClock()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=unused"
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new FixedClock());
        services.AddApplication().AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IActivityRecorder>();

        recorder.Record(new(ActivityEventType.UserAccountCreated, new("subject"), null));
        var db = scope.ServiceProvider.GetRequiredService<KanbanDbContext>();
        var activity = db.Activities.Local.Single();
        activity.OccurredAt.Should().Be(Now.UtcDateTime);
        db.Entry(activity).State.Should().Be(EntityState.Added);
    }

    [Fact]
    public void Record_PreservesProvidedActivityIdAcrossAttempts()
    {
        var recorder = CreateRecorder();
        var activityId = Guid.NewGuid();
        var request = TaskRequest(ActivityEventType.TaskCreated) with { ActivityId = activityId };

        recorder.Record(request);
        recorder.Record(request);
        _stagedActivities.Should().HaveCount(2).And.OnlyContain(activity => activity.Id == activityId);
    }

    [Fact]
    public void Record_RejectsEmptyActivityIdBeforeStaging()
    {
        var recorder = CreateRecorder();
        var request = TaskRequest(ActivityEventType.TaskCreated) with { ActivityId = Guid.Empty };

        var record = () => recorder.Record(request);

        record.Should().Throw<ArgumentException>().WithMessage("Activity ID cannot be empty.*");
        _repository.Verify(repository => repository.Add(It.IsAny<Activity>()), Times.Never);
    }

    [Theory]
    [InlineData(ActivityEventType.StatusCreated, "Order", null, "3", true)]
    [InlineData(ActivityEventType.StatusReordered, "StatusOrder", "before", "after", true)]
    [InlineData(ActivityEventType.StatusUpdated, "Order", "1", "2", false)]
    [InlineData(ActivityEventType.StatusUpdated, "StatusOrder", "before", "after", false)]
    public void StatusFields_AreLimitedToRelevantOperations(ActivityEventType eventType, string field,
        string? previous, string next, bool retained)
    {
        var recorder = CreateRecorder();
        recorder.Record(new(eventType, new(Guid.NewGuid().ToString(), "Status"), "owner",
            Project: new(Guid.NewGuid().ToString(), "Project"),
            Board: new(Guid.NewGuid().ToString(), "Board"),
            FieldChanges: [new(field, previous, next)]));
        _stagedActivities.Single().FieldChanges.Should().HaveCount(retained ? 1 : 0);
    }

    [Theory]
    [InlineData(ActivityEventType.TaskCommentCreated)]
    [InlineData(ActivityEventType.TaskCommentUpdated)]
    [InlineData(ActivityEventType.TaskCommentDeleted)]
    [InlineData(ActivityEventType.TaskReplyCreated)]
    [InlineData(ActivityEventType.TaskReplyUpdated)]
    [InlineData(ActivityEventType.TaskReplyDeleted)]
    public void Record_ExcludesCommentContentFromSnapshotsAndChanges(ActivityEventType eventType)
    {
        var commentId = Guid.NewGuid().ToString();
        Guid? parentCommentId = ActivityEventRules.Classify(eventType).EntityType == ActivityEntityType.TaskReply
            ? Guid.NewGuid() : null;
        CreateRecorder().Record(TaskRequest(eventType) with {
            Entity = new(commentId, "Comment content", "More comment content"),
            ParentCommentId = parentCommentId,
            FieldChanges = [new("Content", "Previous secret", "New secret", "Old label", "New label")]
        });
        var activity = _stagedActivities.Should().ContainSingle().Subject;
        activity.Entity.Should().Be(new ActivityEntitySnapshot(commentId));
        activity.ParentCommentId.Should().Be(parentCommentId);
        activity.FieldChanges.Should().BeEmpty();
        activity.IsSignificantTaskActivity.Should().BeTrue();
    }

    private ActivityRecorder CreateRecorder()
    {
        _repository.Setup(repository => repository.Add(It.IsAny<Activity>()))
            .Callback<Activity>(_stagedActivities.Add);
        return new ActivityRecorder(_repository.Object, new FixedClock());
    }

    private static RecordActivityRequest TaskRequest(ActivityEventType eventType)
    {
        var project = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Project");
        var board = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Board");
        var task = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Task");
        return new(eventType, task, "actor", project, board, task);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
