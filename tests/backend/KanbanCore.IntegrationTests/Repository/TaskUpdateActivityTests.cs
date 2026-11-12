using System.Globalization;
using System.Data.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Application.Features.Tasks.Position;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Services;
using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class TaskUpdateActivityTests : IntegrationTestBase
{
    public TaskUpdateActivityTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData("Title")]
    [InlineData("Description")]
    [InlineData("DueDate")]
    [InlineData("AssigneeUserId")]
    public async Task SingleFieldEdit_RecordsOnlyTheChangedField(string field)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var request = Request(task);
        request = field switch
        {
            "Title" => request with { Title = " Renamed " },
            "Description" => request with { Description = " Description " },
            "DueDate" => request with { DueDate = task.DueDate.AddDays(1) },
            "AssigneeUserId" => request with { AssigneeUserId = " assignee " },
            _ => throw new ArgumentException(nameof(field))
        };

        await Handler(db, identity).HandleAsync(task.BoardId, task.Id, request, default);
        await db.SaveChangesAsync();

        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.TaskUpdated);
        activity.ActorUserId.Should().Be("owner");
        activity.IsSignificantTaskActivity.Should().BeTrue();
        activity.OccurredAt.Kind.Should().Be(DateTimeKind.Utc);
        var change = activity.FieldChanges.Should().ContainSingle().Subject;
        change.FieldName.Should().Be(field);
        if (field == "Title")
        {
            change.OldValue.Should().Be("Task");
            change.NewValue.Should().Be("Renamed");
        }
        if (field == "Description")
        {
            change.OldValue.Should().BeNull();
            change.NewValue.Should().Be("Description");
        }
        if (field == "DueDate")
        {
            change.OldValue.Should().Be(task.DueDate.ToString("O", CultureInfo.InvariantCulture));
            change.NewValue.Should().Be(request.DueDate!.Value.ToString("O", CultureInfo.InvariantCulture));
        }
        if (field == "AssigneeUserId")
        {
            change.OldValue.Should().BeNull();
            change.NewValue.Should().Be("assignee");
            change.NewValueLabel.Should().Be("Original assignee");
        }
    }

    [Fact]
    public async Task MultipleFieldsAndStatus_RecordsOneWorkflowActivityWithAutomaticEffects()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var board = await db.Boards.Include(board => board.Project).Include(board => board.Statuses).SingleAsync();
        var terminal = board.AddStatus("Done", StatusOutcome.Completed);
        db.Statuses.Add(terminal);
        await db.SaveChangesAsync();
        var request = Request(task) with
        {
            Title = "Renamed", Description = "New description", AssigneeUserId = "assignee",
            DueDate = task.DueDate.AddDays(1), StatusId = terminal.Id
        };

        await Handler(db, identity).HandleAsync(task.BoardId, task.Id, request, default);

        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.TaskStatusChanged);
        activity.FieldChanges.Select(change => change.FieldName)
            .Should().BeEquivalentTo("Title", "Description", "AssigneeUserId", "DueDate", "StatusId", "Outcome", "FinishedAt", "BoardFinishedAt");
        activity.Task!.Name.Should().Be("Renamed");
        activity.Board!.Name.Should().Be("Board");
        activity.Project!.Name.Should().Be("Project");
        var savedTask = await observer.TaskItems.SingleAsync();
        savedTask.StatusId.Should().Be(terminal.Id);
        savedTask.FinishedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task LaterRenamesAndUnassignment_PreserveEarlierValuesAndLabels()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var handler = Handler(db, identity);
        await handler.HandleAsync(task.BoardId, task.Id, Request(task) with
        {
            Title = "First edit", Description = "First description", AssigneeUserId = "assignee"
        }, default);
        var firstId = await db.Activities.Select(activity => activity.Id).SingleAsync();
        db.ChangeTracker.Clear();
        var edited = await db.TaskItems.SingleAsync();
        var board = await db.Boards.Include(board => board.Project).Include(board => board.Statuses).SingleAsync();
        board.UpdateInfo("Renamed board", null, null, null);
        board.Project.UpdateInfo("Renamed project", board.Project.Description, null, null);
        await db.SaveChangesAsync();
        var assignee = await identity.Users.SingleAsync();
        assignee.SetDisplayName("Renamed assignee");
        await identity.SaveChangesAsync();

        await handler.HandleAsync(edited.BoardId, edited.Id, Request(edited) with
        {
            Title = "Second edit", Description = null, AssigneeUserId = null
        }, default);

        await using var observer = CreateKanbanDbContext();
        var first = await observer.Activities.SingleAsync(activity => activity.Id == firstId);
        first.Task!.Name.Should().Be("First edit");
        first.Board!.Name.Should().Be("Board");
        first.Project!.Name.Should().Be("Project");
        first.FieldChanges.Single(change => change.FieldName == "AssigneeUserId")
            .NewValueLabel.Should().Be("Original assignee");
        var second = await observer.Activities.SingleAsync(activity => activity.Id != firstId);
        var description = second.FieldChanges.Single(change => change.FieldName == "Description");
        description.OldValue.Should().Be("First description");
        description.NewValue.Should().BeNull();
        var assignment = second.FieldChanges.Single(change => change.FieldName == "AssigneeUserId");
        assignment.OldValue.Should().Be("assignee");
        assignment.OldValueLabel.Should().Be("Renamed assignee");
        assignment.NewValue.Should().BeNull();
    }

    [Fact]
    public async Task NormalizedNoOp_DoesNotRecordActivity()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var update = () => Handler(db, identity).HandleAsync(task.BoardId, task.Id,
            Request(task) with { Title = " Task ", Description = " ", AssigneeUserId = " " }, default);

        await update.Should().ThrowAsync<InvalidInputException>().WithMessage("No changes detected.");

        await db.SaveChangesAsync();
        (await db.Activities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task StatusOnly_DoesNotRecordFieldUpdateActivity()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var board = await db.Boards.Include(board => board.Statuses).SingleAsync();
        var terminal = board.AddStatus("Done", StatusOutcome.Completed);
        db.Statuses.Add(terminal);
        await db.SaveChangesAsync();

        await Handler(db, identity).HandleAsync(task.BoardId, task.Id,
            Request(task) with { StatusId = terminal.Id }, default);

        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.SingleAsync()).EventType.Should().Be(ActivityEventType.TaskStatusChanged);
        (await observer.TaskItems.SingleAsync()).FinishedAt.Should().NotBeNull();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(9, false)]
    [InlineData(9, true)]
    public async Task SubMicrosecondDueDateDifference_DoesNotRecordAnUnchangedDate(int extraTicks, bool changeTitle)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var request = Request(task) with { DueDate = task.DueDate.AddTicks(extraTicks) };
        if (changeTitle)
            request = request with { Title = "Changed" };
        var update = () => Handler(db, identity).HandleAsync(task.BoardId, task.Id, request, default);

        if (changeTitle)
            await update();
        else
            await update.Should().ThrowAsync<InvalidInputException>().WithMessage("No changes detected.");

        await using var observer = CreateKanbanDbContext();
        (await observer.TaskItems.SingleAsync()).DueDate.Should().Be(task.DueDate);
        if (changeTitle)
        {
            var activity = await observer.Activities.SingleAsync();
            activity.FieldChanges.Should().ContainSingle().Which.FieldName.Should().Be(nameof(TaskItem.Title));
        }
        else
        {
            (await observer.Activities.CountAsync()).Should().Be(0);
            (await observer.TaskItems.SingleAsync()).Version.Should().Be(task.Version);
        }
    }

    [Fact]
    public async Task ChangedDueDate_HistoryMatchesThePersistedMicrosecondValue()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var request = Request(task) with { DueDate = task.DueDate.AddDays(1).AddTicks(19) };

        await Handler(db, identity).HandleAsync(task.BoardId, task.Id, request, default);

        await using var observer = CreateKanbanDbContext();
        var saved = await observer.TaskItems.SingleAsync();
        saved.DueDate.Should().Be(task.DueDate.AddDays(1).AddTicks(TimeSpan.TicksPerMicrosecond));
        var change = (await observer.Activities.SingleAsync()).FieldChanges.Should().ContainSingle().Subject;
        change.FieldName.Should().Be(nameof(TaskItem.DueDate));
        change.OldValue.Should().Be(task.DueDate.ToString("O", CultureInfo.InvariantCulture));
        change.NewValue.Should().Be(saved.DueDate.ToString("O", CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("stale")]
    [InlineData("duplicate")]
    [InlineData("unauthorized")]
    [InlineData("invalid")]
    public async Task FailedEdit_DoesNotPersistTaskOrHistory(string failure)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var request = Request(task) with { Title = "Changed" };
        if (failure == "stale")
        {
            await using var competing = CreateKanbanDbContext();
            var winner = await competing.TaskItems.SingleAsync();
            winner.UpdateDetails("Winner", null, null, winner.StatusId, winner.DueDate);
            await competing.SaveChangesAsync();
        }
        if (failure == "duplicate")
        {
            db.TaskItems.Add(new TaskItem(task.BoardId, task.ColumnId, task.StatusId, "Changed", 2, task.DueDate));
            await db.SaveChangesAsync();
        }
        if (failure == "invalid") request = request with { Description = new string('x', 10001) };
        var actor = failure == "unauthorized" ? "outsider" : "owner";
        var update = () => Handler(db, identity, actor: actor).HandleAsync(task.BoardId, task.Id, request, default);

        if (failure == "stale") await update.Should().ThrowAsync<ConcurrencyException>();
        if (failure == "duplicate") await update.Should().ThrowAsync<ConflictException>();
        if (failure == "unauthorized") await update.Should().ThrowAsync<NotFoundException>();
        if (failure == "invalid") await update.Should().ThrowAsync<ArgumentException>();

        await db.SaveChangesAsync(); // Abandoned history must not leak into a later save.
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.TaskItems.SingleAsync(item => item.Id == task.Id)).Title
            .Should().Be(failure == "stale" ? "Winner" : "Task");
    }

    [Fact]
    public async Task ActivitySaveFailure_RollsBackTheTaskAndClearsAbandonedChanges()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var real = new ActivityRecorder(new ActivityRepository(db), TimeProvider.System);
        var duplicateId = Guid.NewGuid();
        real.Record(new(ActivityEventType.UserAccountCreated, new("account"), null, ActivityId: duplicateId));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var update = () => Handler(db, identity, recorder: new DuplicateRecorder(real, duplicateId)).HandleAsync(task.BoardId, task.Id,
            Request(task) with { Title = "Changed" }, default);

        await update.Should().ThrowAsync<ConflictException>();
        db.ChangeTracker.Entries().Should().BeEmpty();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.SingleAsync()).Id.Should().Be(duplicateId);
        (await observer.TaskItems.SingleAsync()).Title.Should().Be("Task");
    }

    [Fact]
    public async Task TransientFailureAfterSave_RetriesWithExactlyOneAccurateActivity()
    {
        var failure = new FailOnceAfterSave();
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);

        await Handler(db, identity).HandleAsync(task.BoardId, task.Id,
            Request(task) with { Title = "Changed" }, default);

        failure.Attempts.Should().Be(2);
        await using var observer = CreateKanbanDbContext();
        var change = (await observer.Activities.SingleAsync()).FieldChanges.Should().ContainSingle().Subject;
        change.OldValue.Should().Be("Task");
        change.NewValue.Should().Be("Changed");
        (await observer.TaskItems.SingleAsync()).Title.Should().Be("Changed");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task UncertainCommit_DoesNotDuplicateHistoryOrRepeatTheEdit(bool committed, bool statusOnly)
    {
        var failure = new UncertainCommit(committed);
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var board = await db.Boards.Include(board => board.Statuses).SingleAsync();
        var terminal = board.AddStatus("Done", StatusOutcome.Completed);
        db.Statuses.Add(terminal);
        await db.SaveChangesAsync();
        failure.Enabled = true;
        var request = Request(task) with { StatusId = terminal.Id };
        if (!statusOnly) request = request with { Title = "Changed" };

        await Handler(db, identity).HandleAsync(task.BoardId, task.Id, request, default);

        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(1);
        var saved = await observer.TaskItems.SingleAsync();
        saved.Title.Should().Be(statusOnly ? "Task" : "Changed");
        saved.StatusId.Should().Be(terminal.Id);
        saved.FinishedAt.Should().NotBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LostCommitAcknowledgement_AccessRevoked_VerifiesPersistenceButStillAuthorizesRetries(bool committed)
    {
        async Task RevokeEditorAccessAsync()
        {
            await using var competing = CreateKanbanDbContext();
            var member = await competing.ProjectMembers.SingleAsync(member => member.UserId == "assignee");
            member.Leave();
            await competing.SaveChangesAsync();
        }

        var failure = new UncertainCommit(committed,
            afterCommit: RevokeEditorAccessAsync, afterRollback: RevokeEditorAccessAsync);
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var board = await db.Boards.Include(board => board.Statuses).SingleAsync();
        var terminal = board.AddStatus("Done", StatusOutcome.Completed);
        db.Statuses.Add(terminal);
        await db.SaveChangesAsync();
        failure.Enabled = true;
        var request = Request(task) with { StatusId = terminal.Id };
        var update = () => Handler(db, identity, actor: "assignee")
            .HandleAsync(task.BoardId, task.Id, request, default);

        if (committed)
            await update();
        else
            await update.Should().ThrowAsync<NotFoundException>().WithMessage("Task not found.");

        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        var saved = await observer.TaskItems.SingleAsync();
        saved.StatusId.Should().Be(committed ? terminal.Id : task.StatusId);
        saved.FinishedAt.HasValue.Should().Be(committed);
        (await observer.ProjectMembers.SingleAsync(member => member.UserId == "assignee")).IsActive.Should().BeFalse();
        (await observer.Activities.CountAsync()).Should().Be(committed ? 1 : 0);
    }

    [Fact]
    public async Task RemovedAssignee_CanBeClearedUsingItsHistoricalIdAsTheLabel()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var assigned = await db.TaskItems.SingleAsync();
        assigned.UpdateDetails(assigned.Title, null, "assignee", assigned.StatusId, assigned.DueDate);
        await new TaskRepository(db, identity).SaveChangesAsync(default);
        identity.Users.Remove(await identity.Users.SingleAsync());
        await identity.SaveChangesAsync();
        var request = Request(assigned) with { AssigneeUserId = null };
        db.ChangeTracker.Clear();

        await Handler(db, identity).HandleAsync(task.BoardId, task.Id, request, default);

        await using var observer = CreateKanbanDbContext();
        var change = (await observer.Activities.SingleAsync()).FieldChanges.Should().ContainSingle().Subject;
        change.OldValue.Should().Be("assignee");
        change.OldValueLabel.Should().Be("assignee");
        change.NewValue.Should().BeNull();
    }

    [Fact]
    public async Task TerminalTransitions_KeepOutcomesNamesAndAutomaticEffectsInOneActivityPerEdit()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var board = await db.Boards.Include(board => board.Statuses).SingleAsync();
        foreach (var outcome in new[] { StatusOutcome.Completed, StatusOutcome.Cancelled, StatusOutcome.Rejected })
            db.Statuses.Add(board.AddStatus(outcome.ToString(), outcome));
        await db.SaveChangesAsync();
        var statusIds = await db.Statuses.ToDictionaryAsync(status => status.Outcome, status => status.Id);
        var previousOutcome = StatusOutcome.None;
        foreach (var outcome in new[] { StatusOutcome.Completed, StatusOutcome.Cancelled, StatusOutcome.Rejected, StatusOutcome.None }) {
            db.ChangeTracker.Clear();
            var previous = await db.TaskItems.AsNoTracking().SingleAsync();
            await Handler(db, identity).HandleAsync(task.BoardId, task.Id,
                Request(previous) with { StatusId = statusIds[outcome] }, default);
            await using var observer = CreateKanbanDbContext();
            var activity = await observer.Activities.OrderByDescending(activity => activity.OccurredAt).FirstAsync();
            activity.EventType.Should().Be(ActivityEventType.TaskStatusChanged);
            activity.ActorUserId.Should().Be("owner");
            var outcomeChange = activity.FieldChanges.Single(change => change.FieldName == "Outcome");
            outcomeChange.OldValue.Should().Be(previousOutcome.ToString());
            outcomeChange.NewValue.Should().Be(outcome.ToString());
            var saved = await observer.TaskItems.SingleAsync();
            var finishedChange = activity.FieldChanges.Single(change => change.FieldName == "FinishedAt");
            finishedChange.OldValue.Should().Be(previous.FinishedAt?.ToString("O", CultureInfo.InvariantCulture));
            finishedChange.NewValue.Should().Be(saved.FinishedAt?.ToString("O", CultureInfo.InvariantCulture));
            previousOutcome = outcome;
        }

        db.ChangeTracker.Clear();
        foreach (var status in await db.Statuses.ToListAsync())
            status.Rename("Renamed " + status.Name);
        await db.SaveChangesAsync();
        await using var history = CreateKanbanDbContext();
        var activities = await history.Activities.OrderBy(activity => activity.OccurredAt).ToListAsync();
        activities.Should().HaveCount(4);
        var firstStatus = activities[0].FieldChanges.Single(change => change.FieldName == "StatusId");
        firstStatus.OldValueLabel.Should().Be("Open");
        firstStatus.NewValueLabel.Should().Be("Completed");
        (await history.TaskItems.SingleAsync()).FinishedAt.Should().BeNull();
        (await history.Boards.SingleAsync()).FinishedAt.Should().BeNull();
    }

    [Fact]
    public async Task StatusTransitionWithSameOutcome_PreservesFinishedAtWithoutTimestampActivity()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var board = await db.Boards.Include(board => board.Columns).Include(board => board.Statuses).SingleAsync();
        var done = board.AddStatus("Done", StatusOutcome.Completed);
        var approved = board.AddStatus("Approved", StatusOutcome.Completed);
        db.AddRange(done, approved);
        await db.SaveChangesAsync();
        await Handler(db, identity).HandleAsync(task.BoardId, task.Id, Request(task) with { StatusId = done.Id }, default);
        db.ChangeTracker.Clear();
        var completed = await db.TaskItems.SingleAsync();
        await Handler(db, identity).HandleAsync(task.BoardId, task.Id, Request(completed) with { StatusId = approved.Id }, default);
        await using var observer = CreateKanbanDbContext();
        var latest = await observer.Activities.OrderByDescending(activity => activity.OccurredAt).FirstAsync();
        latest.FieldChanges.Should().ContainSingle().Which.FieldName.Should().Be("StatusId");
        (await observer.TaskItems.SingleAsync()).FinishedAt.Should().Be(completed.FinishedAt);
        (await observer.Activities.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task ColumnMove_ShiftsSiblingsButRecordsOnlyTheMovedTaskWithHistoricalNames()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var board = await db.Boards.Include(board => board.Columns).Include(board => board.Statuses).SingleAsync();
        var target = board.AddColumn("Doing");
        db.Columns.Add(target);
        db.TaskItems.Add(new TaskItem(board.Id, target.Id, task.StatusId, "Sibling", 1, task.DueDate));
        await db.SaveChangesAsync();

        await PositionHandler(db, identity).HandleAsync(board.Id, task.Id, new(target.Id, 1, task.Version), default);

        db.ChangeTracker.Clear();
        foreach (var column in await db.Columns.ToListAsync())
            column.Rename("Renamed " + column.Name);
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.TaskMoved);
        activity.ActorUserId.Should().Be("owner");
        var change = activity.FieldChanges.Should().ContainSingle().Subject;
        change.OldValue.Should().Be(task.ColumnId.ToString());
        change.NewValue.Should().Be(target.Id.ToString());
        change.OldValueLabel.Should().Be("Tasks");
        change.NewValueLabel.Should().Be("Doing");
        (await observer.TaskItems.SingleAsync(item => item.Title == "Sibling")).Order.Should().Be(2);
    }

    [Fact]
    public async Task SameColumnNoOpAndReorder_DoNotCreateWorkflowActivities()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        db.TaskItems.Add(new TaskItem(task.BoardId, task.ColumnId, task.StatusId, "Sibling", 2, task.DueDate));
        await db.SaveChangesAsync();
        await PositionHandler(db, identity).HandleAsync(task.BoardId, task.Id, new(task.ColumnId, 1, task.Version), default);
        await PositionHandler(db, identity).HandleAsync(task.BoardId, task.Id, new(task.ColumnId, 99, task.Version), default);
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.TaskItems.SingleAsync(item => item.Id == task.Id)).Order.Should().Be(2);
    }

    [Fact]
    public async Task StatusConfigurationChange_RecordsEachAutomaticTaskTransitionAndSharedBoardEffectOnce()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var inactive = new TaskItem(task.BoardId, task.ColumnId, task.StatusId, "Inactive", 2, task.DueDate);
        inactive.SetActiveState(false);
        db.TaskItems.Add(inactive);
        await db.SaveChangesAsync();
        var status = await db.Statuses.SingleAsync();

        await StatusHandler(db, identity).HandleAsync(task.BoardId, status.Id,
            new("Finished", status.Version, StatusOutcome.Rejected), default);

        await using var observer = CreateKanbanDbContext();
        var activities = await observer.Activities.ToListAsync();
        activities.Should().HaveCount(3);
        activities.Should().ContainSingle(activity => activity.EventType == ActivityEventType.StatusUpdated);
        var taskActivities = activities.Where(activity => activity.EntityType == ActivityEntityType.Task).ToList();
        taskActivities.Should().HaveCount(2).And.OnlyContain(activity =>
            activity.EventType == ActivityEventType.TaskStatusChanged && activity.ActorUserId == "owner");
        foreach (var activity in taskActivities) {
            var change = activity.FieldChanges.Single(change => change.FieldName == "Outcome");
            change.OldValue.Should().Be("None");
            change.NewValue.Should().Be("Rejected");
            change.OldValueLabel.Should().Be("Open");
            change.NewValueLabel.Should().Be("Finished");
            activity.FieldChanges.Should().NotContain(change => change.FieldName == "StatusId");
        }
        activities.SelectMany(activity => activity.FieldChanges).Count(change => change.FieldName == "BoardFinishedAt")
            .Should().Be(1);
        (await observer.TaskItems.ToListAsync()).Should().OnlyContain(item => item.FinishedAt != null);
    }

    [Theory]
    [InlineData("move")]
    [InlineData("status")]
    public async Task WorkflowActivityFailure_RollsBackBusinessChangesAndLeavesNoAbandonedHistory(string operation)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var board = await db.Boards.Include(board => board.Columns).Include(board => board.Statuses).SingleAsync();
        var target = board.AddColumn("Target");
        db.Columns.Add(target);
        await db.SaveChangesAsync();
        var status = await db.Statuses.SingleAsync();
        var real = new ActivityRecorder(new ActivityRepository(db), TimeProvider.System);
        var duplicateId = Guid.NewGuid();
        real.Record(new(ActivityEventType.UserAccountCreated, new("account"), null, ActivityId: duplicateId));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var failing = new DuplicateRecorder(real, duplicateId);
        Func<Task> change = operation == "move"
            ? () => PositionHandler(db, identity, failing).HandleAsync(task.BoardId, task.Id, new(target.Id, 1, task.Version), default)
            : () => StatusHandler(db, identity, failing).HandleAsync(task.BoardId, status.Id,
                new(status.Name, status.Version, StatusOutcome.Completed), default);
        await change.Should().ThrowAsync<DbUpdateException>();
        db.ChangeTracker.Entries().Should().BeEmpty();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.SingleAsync()).Id.Should().Be(duplicateId);
        var saved = await observer.TaskItems.SingleAsync();
        saved.ColumnId.Should().Be(task.ColumnId);
        saved.FinishedAt.Should().BeNull();
        (await observer.Statuses.SingleAsync()).Outcome.Should().Be(StatusOutcome.None);
        (await observer.Boards.SingleAsync()).FinishedAt.Should().BeNull();
    }

    [Theory]
    [InlineData("move", true)]
    [InlineData("move", false)]
    [InlineData("status", true)]
    [InlineData("status", false)]
    public async Task WorkflowUncertainCommit_RecordsExactlyOneTransition(string operation, bool committed)
    {
        var failure = new UncertainCommit(committed);
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure()).AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var board = await db.Boards.Include(board => board.Columns).Include(board => board.Statuses).SingleAsync();
        var target = board.AddColumn("Target");
        db.Columns.Add(target);
        await db.SaveChangesAsync();
        var status = await db.Statuses.SingleAsync();
        if (operation == "status") {
            db.TaskItems.Add(new TaskItem(task.BoardId, task.ColumnId, task.StatusId, "Second task", 2, task.DueDate));
            await db.SaveChangesAsync();
        }
        failure.Enabled = true;
        if (operation == "move")
            await PositionHandler(db, identity).HandleAsync(task.BoardId, task.Id, new(target.Id, 1, task.Version), default);
        else
            await StatusHandler(db, identity).HandleAsync(task.BoardId, status.Id,
                new(status.Name, status.Version, StatusOutcome.Cancelled), default);
        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(operation == "status" ? 3 : 1);
    }

    [Theory]
    [InlineData("move", "stale")]
    [InlineData("move", "unauthorized")]
    [InlineData("move", "invalid")]
    [InlineData("status", "stale")]
    [InlineData("status", "unauthorized")]
    [InlineData("status", "noop")]
    public async Task FailedWorkflow_DoesNotPersistHistoryOrAutomaticEffects(string operation, string failure)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db, identity);
        var board = await db.Boards.Include(board => board.Columns).SingleAsync();
        var target = board.AddColumn("Target");
        db.Columns.Add(target);
        await db.SaveChangesAsync();
        var status = await db.Statuses.SingleAsync();
        var statusVersion = status.Version;
        if (failure == "stale") {
            await using var competing = CreateKanbanDbContext();
            if (operation == "move") {
                var winner = await competing.TaskItems.SingleAsync();
                winner.UpdateDetails("Winner", null, null, winner.StatusId, winner.DueDate);
            } else {
                (await competing.Statuses.SingleAsync()).Rename("Winner");
            }
            await competing.SaveChangesAsync();
        }
        var actor = failure == "unauthorized" ? "outsider" : "owner";
        var outcome = failure == "noop" ? StatusOutcome.None : StatusOutcome.Completed;
        Func<Task> change = operation == "move"
            ? () => PositionHandler(db, identity, actor: actor).HandleAsync(task.BoardId, task.Id,
                new(failure == "invalid" ? Guid.NewGuid() : target.Id, 1, task.Version), default)
            : () => StatusHandler(db, identity, actor: actor).HandleAsync(task.BoardId, status.Id,
                new(status.Name, statusVersion, outcome), default);
        if (failure == "stale")
            await change.Should().ThrowAsync<ConcurrencyException>();
        else if (failure == "noop")
            await change.Should().ThrowAsync<InvalidInputException>();
        else
            await change.Should().ThrowAsync<NotFoundException>();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.TaskItems.SingleAsync()).ColumnId.Should().Be(task.ColumnId);
        (await observer.TaskItems.SingleAsync()).FinishedAt.Should().BeNull();
        (await observer.Boards.SingleAsync()).FinishedAt.Should().BeNull();
    }

    private static UpdateTaskPositionHandler PositionHandler(KanbanDbContext db, AppDbContext identity, IActivityRecorder? recorder = null,
        string actor = "owner")
        => new(new CurrentUser(actor), new TaskRepository(db, identity), new TaskNotifier(),
            recorder ?? new ActivityRecorder(new ActivityRepository(db), TimeProvider.System), new KanbanUnitOfWork(db));

    private static UpdateStatusHandler StatusHandler(KanbanDbContext db, AppDbContext identity, IActivityRecorder? recorder = null,
        string actor = "owner")
        => new(new StatusRepository(db), new CurrentUser(actor), new TaskNotifier(), new TaskRepository(db, identity),
            recorder ?? new ActivityRecorder(new ActivityRepository(db), TimeProvider.System), new KanbanUnitOfWork(db));

    private static UpdateTaskHandler Handler(KanbanDbContext db, AppDbContext identity,
        string actor = "owner", IActivityRecorder? recorder = null)
        => new(new CurrentUser(actor), new UserService(db, identity, Options.Create(new ProjectOptions()), new CurrentUser("admin")),
            new TaskRepository(db, identity),
            new TaskNotifier(), recorder ?? new ActivityRecorder(new ActivityRepository(db), TimeProvider.System),
            new KanbanUnitOfWork(db));

    private static UpdateTaskRequest Request(TaskItem task)
        => new(task.Title, task.Description, task.AssigneeUserId, task.StatusId, task.DueDate, task.Version);

    private static async Task<TaskItem> SeedAsync(KanbanDbContext db, AppDbContext identity)
    {
        var assignee = new ApplicationUser { Id = "assignee", UserName = "assignee", NormalizedUserName = "ASSIGNEE" };
        assignee.SetDisplayName("Original assignee");
        identity.Users.Add(assignee);
        await identity.SaveChangesAsync();
        var project = new Project("Project", "Description", "owner");
        project.AddMember("assignee");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var status = board.AddStatus("Open");
        var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow.Date.AddDays(1));
        db.AddRange(project, board, task);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return task;
    }

    private sealed class CurrentUser : ICurrentUser
    {
        private readonly string _actor;

        public CurrentUser(string actor)
        {
            _actor = actor;
        }

        public string UserId => _actor;
    }

    private sealed class DuplicateRecorder : IActivityRecorder
    {
        private bool injected;

        private readonly IActivityRecorder _recorder;
        private readonly Guid _duplicateId;

        public DuplicateRecorder(IActivityRecorder recorder, Guid duplicateId)
        {
            _recorder = recorder;
            _duplicateId = duplicateId;
        }

        public void Record(RecordActivityRequest request)
        {
            if (!injected) {
                injected = true;
                request = request with { ActivityId = _duplicateId };
            }
            _recorder.Record(request);
        }
        public Task<bool> IsRecordedAsync(Guid activityId, CancellationToken ct) => _recorder.IsRecordedAsync(activityId, ct);
    }

    private sealed class TaskNotifier : IBoardChangeNotifier
    {
        public Task NotifyAsync(KanbanCore.Application.Features.Tasks.BoardTasksChanged notification, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task NotifyAsync(KanbanCore.Application.Features.Boards.BoardResourceChanged notification, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task NotifyAsync(KanbanCore.Application.Features.Columns.BoardColumnsChanged notification, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task NotifyAsync(KanbanCore.Application.Features.Statuses.BoardStatusesChanged notification, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task NotifyAsync(KanbanCore.Application.Features.TaskComments.TaskCommentsChanged notification, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class FailOnceAfterSave : SaveChangesInterceptor
    {
        public int Attempts { get; private set; }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<KanbanCore.Domain.Entities.Activity>().Any())
            {
                Attempts++;
                if (Attempts == 1)
                    throw new NpgsqlException("Simulated transient failure after saving.", new IOException());
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class UncertainCommit
        : DbTransactionInterceptor
    {
        private readonly bool _committed;
        private readonly Func<Task>? _afterCommit;
        private readonly Func<Task>? _afterRollback;

        public UncertainCommit(bool committed, Func<Task>? afterCommit = null, Func<Task>? afterRollback = null)
        {
            _committed = committed;
            _afterCommit = afterCommit;
            _afterRollback = afterRollback;
        }

        public bool Enabled { get; set; }
        public bool FaultInjected { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Enabled && !FaultInjected && !_committed)
            {
                FaultInjected = true;
                await transaction.RollbackAsync(cancellationToken);
                if (_afterRollback is not null)
                    await _afterRollback();
                throw new NpgsqlException("Simulated failed commit.", new IOException());
            }
            return result;
        }

        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Enabled && !FaultInjected && _committed)
            {
                FaultInjected = true;
                if (_afterCommit is not null)
                    await _afterCommit();
                throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
            }
        }
    }
}
