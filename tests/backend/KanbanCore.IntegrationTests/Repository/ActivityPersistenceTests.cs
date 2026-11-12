using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class ActivityPersistenceTests : IntegrationTestBase
{
    public ActivityPersistenceTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task RoundTrip_PreservesEveryScopeAndImmutableHistoricalValues()
    {
        var project = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Historical project", "Old description");
        var board = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Historical board");
        var task = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Historical task", "");
        var occurredAt = new DateTime(2026, 10, 26, 1, 2, 3, DateTimeKind.Utc);
        Activity[] activities =
        [
            new(ActivityEventType.UserAccountDeleted, new("deleted-account"), "different-actor", occurredAt),
            new(ActivityEventType.ProjectDeleted, project, null, occurredAt, project),
            new(ActivityEventType.BoardDeleted, board, "deleted-actor", occurredAt, project, board),
            new(ActivityEventType.TaskStatusChanged, task, "deleted-actor", occurredAt, project, board, task,
                [new("StatusId", "old-id", "new-id", "Old status", "New status"), new("Description", null, " ")])
        ];
        await using var db = CreateKanbanDbContext();
        db.Activities.AddRange(activities);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var persisted = await db.Activities.AsNoTracking().ToListAsync();
        persisted.Should().BeEquivalentTo(activities);
        var storedEventIds = await db.Database.SqlQueryRaw<int>("""
            SELECT "EventType" AS "Value" FROM "Activities" ORDER BY "EventType"
            """).ToListAsync();
        storedEventIds.Should().Equal(7, 102, 202, 508);
        persisted.Should().OnlyContain(activity => activity.OccurredAt.Kind == DateTimeKind.Utc);
        var changes = persisted.Single(activity => activity.TaskId != null).FieldChanges;
        ((IList<ActivityFieldChange>)changes).IsReadOnly.Should().BeTrue();

        // A tracked immutable record must not produce a spurious JSON update.
        await db.Activities.LoadAsync();
        db.ChangeTracker.HasChanges().Should().BeFalse();
        (await db.SaveChangesAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DeletingLiveHierarchyAndAccount_PreservesHistoryAndUnrelatedEntities()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var user = new ApplicationUser { Id = Guid.NewGuid().ToString(), UserName = "history-owner" };
        identity.Users.Add(user);
        await identity.SaveChangesAsync();
        var project = new Project("Original project", "Original description", user.Id);
        var unrelated = new Project("Unrelated", "Keep this project", "other-owner");
        var board = new Board(project.Id, "Original board");
        var column = board.AddColumn("Tasks");
        var status = board.AddStatus("Open");
        var task = new TaskItem(board.Id, column.Id, status.Id, "Original task", 1, DateTime.UtcNow);
        db.AddRange(project, unrelated, board, task);
        var projectSnapshot = new ActivityEntitySnapshot(project.Id.ToString(), project.Name, project.Description);
        var boardSnapshot = new ActivityEntitySnapshot(board.Id.ToString(), board.Name);
        var taskSnapshot = new ActivityEntitySnapshot(task.Id.ToString(), task.Title);
        var occurredAt = new DateTime(2026, 10, 26, 1, 2, 3, DateTimeKind.Utc);
        Activity[] activities =
        [
            new(ActivityEventType.TaskDeleted, taskSnapshot, user.Id, occurredAt, projectSnapshot, boardSnapshot, taskSnapshot),
            new(ActivityEventType.UserAccountDeleted, new(user.Id), user.Id, occurredAt),
            new(ActivityEventType.ProjectCreated, new(unrelated.Id.ToString(), unrelated.Name), null, occurredAt,
                new(unrelated.Id.ToString(), unrelated.Name))
        ];
        db.Activities.AddRange(activities);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await db.TaskItems.Where(item => item.Id == task.Id).ExecuteDeleteAsync();
        await db.Boards.Where(item => item.Id == board.Id).ExecuteDeleteAsync();
        await db.Projects.Where(item => item.Id == project.Id).ExecuteDeleteAsync();
        await identity.Users.Where(item => item.Id == user.Id).ExecuteDeleteAsync();

        (await db.Activities.AsNoTracking().ToListAsync()).Should().BeEquivalentTo(activities);
        (await db.Projects.AsNoTracking().SingleAsync()).Id.Should().Be(unrelated.Id);
    }

    [Fact]
    public async Task UpgradeAndRollback_PreserveExistingDataAndLeaveModelInSync()
    {
        await using var db = CreateKanbanDbContext();
        var migrator = db.GetService<IMigrator>();
        var project = new Project("Existing project", "Preserved across migration", "existing-owner");
        var board = new Board(project.Id, "Existing board");
        db.AddRange(project, board);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var beforeProject = await db.Projects.AsNoTracking().SingleAsync();
        var beforeBoard = await db.Boards.AsNoTracking().SingleAsync();
        try
        {
            await migrator.MigrateAsync("20261024093450_ProtectTaskDiscussions");
            await migrator.MigrateAsync();
            db.Database.HasPendingModelChanges().Should().BeFalse();
            (await db.Projects.AsNoTracking().SingleAsync()).Should().BeEquivalentTo(beforeProject);
            (await db.Boards.AsNoTracking().SingleAsync()).Should().BeEquivalentTo(beforeBoard);
            db.Activities.Add(new Activity(ActivityEventType.ProjectDeleted,
                new(project.Id.ToString(), project.Name), null, DateTime.UtcNow,
                new(project.Id.ToString(), project.Name)));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await migrator.MigrateAsync("20261024093450_ProtectTaskDiscussions");
            (await db.Projects.AsNoTracking().SingleAsync()).Should().BeEquivalentTo(beforeProject);
            (await db.Boards.AsNoTracking().SingleAsync()).Should().BeEquivalentTo(beforeBoard);
        }
        finally
        {
            await migrator.MigrateAsync();
        }
    }

    [Fact]
    public async Task HistoryQueries_FilterEachContextAndOrderTimestampTiesById()
    {
        await using var db = CreateKanbanDbContext();
        var project = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Project");
        var board = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Board");
        var task = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Task");
        var occurredAt = new DateTime(2026, 10, 26, 1, 2, 3, DateTimeKind.Utc);
        Activity[] taskActivities =
        [
            new(ActivityEventType.TaskUpdated, task, null, occurredAt, project, board, task),
            new(ActivityEventType.TaskUpdated, task, null, occurredAt, project, board, task),
            new(ActivityEventType.TaskUpdated, task, null, occurredAt.AddMinutes(1), project, board, task)
        ];
        Activity[] accountActivities =
        [
            new(ActivityEventType.UserAccountProfileUpdated, new("subject"), "actor", occurredAt),
            new(ActivityEventType.UserAccountProfileUpdated, new("subject"), null, occurredAt.AddMinutes(1))
        ];
        db.Activities.AddRange(taskActivities);
        db.Activities.AddRange(accountActivities);
        db.Activities.Add(new Activity(ActivityEventType.UserAccountProfileUpdated, new("actor"), "subject", occurredAt));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var expected = taskActivities.OrderByDescending(activity => activity.OccurredAt)
            .ThenByDescending(activity => activity.Id).Select(activity => activity.Id).ToArray();
        var projectId = Guid.Parse(project.Id);
        var boardId = Guid.Parse(board.Id);
        var taskId = Guid.Parse(task.Id);
        var projectIds = await db.Activities.Where(activity => activity.ProjectId == projectId)
            .OrderByDescending(activity => activity.OccurredAt).ThenByDescending(activity => activity.Id)
            .Select(activity => activity.Id).ToListAsync();
        var boardIds = await db.Activities.Where(activity => activity.BoardId == boardId)
            .OrderByDescending(activity => activity.OccurredAt).ThenByDescending(activity => activity.Id)
            .Select(activity => activity.Id).ToListAsync();
        var taskIds = await db.Activities.Where(activity => activity.TaskId == taskId)
            .OrderByDescending(activity => activity.OccurredAt).ThenByDescending(activity => activity.Id)
            .Select(activity => activity.Id).ToListAsync();
        var accountIds = await db.Activities
            .Where(activity => activity.Scope == ActivityScope.UserAccount && activity.EntityId == "subject")
            .OrderByDescending(activity => activity.OccurredAt).ThenByDescending(activity => activity.Id)
            .Select(activity => activity.Id).ToListAsync();

        projectIds.Should().Equal(expected);
        boardIds.Should().Equal(expected);
        taskIds.Should().Equal(expected);
        accountIds.Should().Equal(accountActivities.Reverse().Select(activity => activity.Id));
    }

    [Fact]
    public async Task Schema_HasChronologicalIndexesAndNoLiveEntityRelationships()
    {
        await using var db = CreateKanbanDbContext();
        var activityType = db.Model.FindEntityType(typeof(Activity))!;
        activityType.GetForeignKeys().Should().BeEmpty();
        var indexes = await db.Database.SqlQueryRaw<string>("""
            SELECT indexdef AS "Value" FROM pg_indexes WHERE schemaname = 'public' AND tablename = 'Activities'
            """).ToListAsync();
        foreach (var key in new[] { "ProjectId", "BoardId", "TaskId" })
            indexes.Should().Contain(definition => definition.Contains($"(\"{key}\", \"OccurredAt\", \"Id\")"));
        indexes.Should().Contain(definition => definition.Contains("(\"Scope\", \"EntityId\", \"OccurredAt\", \"Id\")"));
        var foreignKeyCount = await db.Database.SqlQueryRaw<int>("""
            SELECT count(*)::int AS "Value" FROM pg_constraint
            WHERE contype = 'f' AND (conrelid = '"Activities"'::regclass OR confrelid = '"Activities"'::regclass)
            """).SingleAsync();
        foreignKeyCount.Should().Be(0);
    }
}
