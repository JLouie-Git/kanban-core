using FluentAssertions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class ActivityRecordingTests : IntegrationTestBase
{
    public ActivityRecordingTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task Record_StagesIndividualActivitiesUntilCallerSavesBusinessChanges()
    {
        await using var db = CreateKanbanDbContext();
        var recorder = new ActivityRecorder(new ActivityRepository(db), TimeProvider.System);
        var project = new Project("Project", "Description", "owner");
        db.Projects.Add(project);
        var snapshot = new ActivityEntitySnapshot(project.Id.ToString(), project.Name, project.Description);
        recorder.Record(new(ActivityEventType.ProjectCreated, snapshot, "owner", snapshot));
        recorder.Record(new(ActivityEventType.UserAccountPasswordChanged, new("missing-account"), null,
            FieldChanges: [new("PasswordHash", "old-secret", "new-secret")]));
        var staged = db.Activities.Local.ToArray();

        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.Projects.CountAsync()).Should().Be(0);

        await db.SaveChangesAsync();

        (await observer.Projects.CountAsync()).Should().Be(1);
        var persisted = await observer.Activities.AsNoTracking().ToListAsync();
        persisted.Should().BeEquivalentTo(staged, options => options
            .Using<DateTime>(context => context.Subject.Should().BeCloseTo(context.Expectation, TimeSpan.FromMicroseconds(1)))
            .WhenTypeIs<DateTime>());
        persisted.Single(activity => activity.EventType == ActivityEventType.UserAccountPasswordChanged)
            .FieldChanges.Should().BeEmpty();
    }

    [Fact]
    public async Task CallerRollback_DiscardsHistoryAndBusinessChangesTogether()
    {
        await using var db = CreateKanbanDbContext();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var project = new Project("Rolled back", "Description", "owner");
            db.Projects.Add(project);
            var snapshot = new ActivityEntitySnapshot(project.Id.ToString(), project.Name);
            new ActivityRecorder(new ActivityRepository(db), TimeProvider.System)
                .Record(new(ActivityEventType.ProjectCreated, snapshot, null, snapshot));
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
        });

        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.Projects.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveChanges_BusinessConstraintFailure_DiscardsActivitiesAndBusinessChanges()
    {
        await using var db = CreateKanbanDbContext();
        var existing = new Project("Existing project", "Description", "owner");
        db.Projects.Add(existing);
        await db.SaveChangesAsync();

        var duplicate = new Project(existing.Name, "Duplicate", existing.OwnerUserId);
        db.Projects.Add(duplicate);
        var snapshot = new ActivityEntitySnapshot(duplicate.Id.ToString(), duplicate.Name);
        new ActivityRecorder(new ActivityRepository(db), TimeProvider.System)
            .Record(new(ActivityEventType.ProjectCreated, snapshot, "owner", snapshot));

        var save = () => db.SaveChangesAsync();
        var failure = await save.Should().ThrowAsync<DbUpdateException>();
        failure.Which.InnerException.Should().BeOfType<PostgresException>()
            .Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);

        await using var observer = CreateKanbanDbContext();
        (await observer.Projects.AsNoTracking().SingleAsync()).Id.Should().Be(existing.Id);
        (await observer.ProjectMembers.CountAsync()).Should().Be(1);
        (await observer.Activities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveChanges_ActivityConstraintFailure_DiscardsBusinessChangesAndOtherActivities()
    {
        Guid existingActivityId;
        await using (var seed = CreateKanbanDbContext())
        {
            new ActivityRecorder(new ActivityRepository(seed), TimeProvider.System)
                .Record(new(ActivityEventType.UserAccountCreated, new("subject"), null));
            await seed.SaveChangesAsync();
            existingActivityId = seed.Activities.Local.Single().Id;
        }

        await using var db = CreateKanbanDbContext();
        var project = new Project("Must roll back", "Description", "owner");
        db.Projects.Add(project);
        var snapshot = new ActivityEntitySnapshot(project.Id.ToString(), project.Name);
        var recorder = new ActivityRecorder(new ActivityRepository(db), TimeProvider.System);
        recorder.Record(new(ActivityEventType.ProjectCreated, snapshot, "owner", snapshot));
        // Force a real PostgreSQL insert failure without changing the production schema.
        recorder.Record(new(ActivityEventType.UserAccountCreated, new("other-subject"), null,
            ActivityId: existingActivityId));

        var save = () => db.SaveChangesAsync();
        var failure = await save.Should().ThrowAsync<DbUpdateException>();
        var postgresFailure = failure.Which.InnerException.Should().BeOfType<PostgresException>().Subject;
        postgresFailure.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
        postgresFailure.ConstraintName.Should().Be("PK_Activities");

        await using var observer = CreateKanbanDbContext();
        (await observer.Projects.CountAsync()).Should().Be(0);
        (await observer.ProjectMembers.CountAsync()).Should().Be(0);
        (await observer.Activities.AsNoTracking().SingleAsync()).Id.Should().Be(existingActivityId);
    }

    [Fact]
    public async Task Transaction_BusinessFailureAfterSave_RollsBackPreviouslySavedBusinessChangesAndHistory()
    {
        await using var db = CreateKanbanDbContext();
        var operation = () => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var project = new Project("Must roll back", "Description", "owner");
            db.Projects.Add(project);
            var snapshot = new ActivityEntitySnapshot(project.Id.ToString(), project.Name);
            new ActivityRecorder(new ActivityRepository(db), TimeProvider.System)
                .Record(new(ActivityEventType.ProjectCreated, snapshot, "owner", snapshot));
            await db.SaveChangesAsync();

            // A subsequent business rule failure must unwind the caller's transaction.
            project.RemoveMember(project.OwnerUserId);
            await transaction.CommitAsync();
        });

        await operation.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Cannot remove the project owner.");

        await using var observer = CreateKanbanDbContext();
        (await observer.Projects.CountAsync()).Should().Be(0);
        (await observer.ProjectMembers.CountAsync()).Should().Be(0);
        (await observer.Activities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Transaction_ActivityFailureAfterBusinessSave_RollsBackEntireOperation()
    {
        Guid existingActivityId;
        await using (var seed = CreateKanbanDbContext())
        {
            new ActivityRecorder(new ActivityRepository(seed), TimeProvider.System)
                .Record(new(ActivityEventType.UserAccountCreated, new("subject"), null));
            await seed.SaveChangesAsync();
            existingActivityId = seed.Activities.Local.Single().Id;
        }

        await using var db = CreateKanbanDbContext();
        var operation = () => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var project = new Project("Must roll back", "Description", "owner");
            db.Projects.Add(project);
            await db.SaveChangesAsync();

            var snapshot = new ActivityEntitySnapshot(project.Id.ToString(), project.Name);
            var recorder = new ActivityRecorder(new ActivityRepository(db), TimeProvider.System);
            recorder.Record(new(ActivityEventType.ProjectCreated, snapshot, "owner", snapshot));
            await db.SaveChangesAsync();

            recorder.Record(new(ActivityEventType.UserAccountCreated, new("other-subject"), null,
                ActivityId: existingActivityId));
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });

        var failure = await operation.Should().ThrowAsync<DbUpdateException>();
        failure.Which.InnerException.Should().BeOfType<PostgresException>()
            .Which.ConstraintName.Should().Be("PK_Activities");

        await using var observer = CreateKanbanDbContext();
        (await observer.Projects.CountAsync()).Should().Be(0);
        (await observer.ProjectMembers.CountAsync()).Should().Be(0);
        (await observer.Activities.AsNoTracking().SingleAsync()).Id.Should().Be(existingActivityId);
    }

    [Fact]
    public async Task Transaction_MultipleSaves_CommitsAllActivitiesWithBusinessChanges()
    {
        await using var db = CreateKanbanDbContext();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var recorder = new ActivityRecorder(new ActivityRepository(db), TimeProvider.System);
            var project = new Project("Created", "Description", "owner");
            db.Projects.Add(project);
            var created = new ActivityEntitySnapshot(project.Id.ToString(), project.Name);
            recorder.Record(new(ActivityEventType.ProjectCreated, created, "owner", created));
            await db.SaveChangesAsync();

            project.UpdateInfo("Updated", project.Description, null, null);
            var updated = new ActivityEntitySnapshot(project.Id.ToString(), project.Name);
            recorder.Record(new(ActivityEventType.ProjectUpdated, updated, "owner", updated));
            await db.SaveChangesAsync();

            await using var observer = CreateKanbanDbContext();
            (await observer.Projects.CountAsync()).Should().Be(0);
            (await observer.Activities.CountAsync()).Should().Be(0);
            await transaction.CommitAsync();
        });

        await using var verification = CreateKanbanDbContext();
        var persistedProject = await verification.Projects.AsNoTracking().SingleAsync();
        persistedProject.Name.Should().Be("Updated");
        var activities = await verification.Activities.AsNoTracking().ToListAsync();
        activities.Should().HaveCount(2).And.OnlyContain(activity => activity.ProjectId == persistedProject.Id);
        activities.Single(activity => activity.EventType == ActivityEventType.ProjectCreated).Entity.Name.Should().Be("Created");
        activities.Single(activity => activity.EventType == ActivityEventType.ProjectUpdated).Entity.Name.Should().Be("Updated");
    }

    [Fact]
    public async Task SaveChanges_OptimisticConcurrencyConflict_DiscardsLosingActivityAndBusinessChanges()
    {
        await using var winner = CreateKanbanDbContext();
        var project = new Project("Original", "Description", "owner");
        winner.Projects.Add(project);
        await winner.SaveChangesAsync();

        await using var loser = CreateKanbanDbContext();
        var staleProject = await loser.Projects.SingleAsync(item => item.Id == project.Id);
        var staleVersion = staleProject.Version;
        project.UpdateInfo("Winner", project.Description, null, null);
        var winnerSnapshot = new ActivityEntitySnapshot(project.Id.ToString(), project.Name);
        new ActivityRecorder(new ActivityRepository(winner), TimeProvider.System)
            .Record(new(ActivityEventType.ProjectUpdated, winnerSnapshot, "owner", winnerSnapshot));
        var winnerActivityId = winner.Activities.Local.Single().Id;
        await winner.SaveChangesAsync();
        project.Version.Should().NotBe(staleVersion);

        staleProject.UpdateInfo("Loser", staleProject.Description, null, null);
        // An unrelated valid insert in the same save must also roll back on conflict.
        loser.Projects.Add(new Project("Must roll back", "Description", "owner"));
        var loserSnapshot = new ActivityEntitySnapshot(staleProject.Id.ToString(), staleProject.Name);
        new ActivityRecorder(new ActivityRepository(loser), TimeProvider.System)
            .Record(new(ActivityEventType.ProjectUpdated, loserSnapshot, "owner", loserSnapshot));

        var save = () => loser.SaveChangesAsync();
        await save.Should().ThrowAsync<DbUpdateConcurrencyException>();

        await using var observer = CreateKanbanDbContext();
        var persistedProject = await observer.Projects.AsNoTracking().SingleAsync();
        persistedProject.Name.Should().Be("Winner");
        persistedProject.Version.Should().Be(project.Version);
        (await observer.Activities.AsNoTracking().SingleAsync()).Id.Should().Be(winnerActivityId);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SaveChanges_RejectsHistoryUpdatesAndDeletes(bool delete, bool saveAsync)
    {
        await using var db = CreateKanbanDbContext();
        new ActivityRecorder(new ActivityRepository(db), TimeProvider.System)
            .Record(new(ActivityEventType.UserAccountCreated, new("subject"), null));
        await db.SaveChangesAsync();
        var activity = db.Activities.Local.Single();
        if (delete)
            db.Activities.Remove(activity);
        else
            db.Entry(activity).Property(item => item.ActorUserId).CurrentValue = "replacement-actor";

        var save = async () =>
        {
            if (saveAsync)
                await db.SaveChangesAsync();
            else
                db.SaveChanges();
        };
        await save.Should().ThrowAsync<InvalidOperationException>().WithMessage("Activity history*");

        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.AsNoTracking().SingleAsync()).ActorUserId.Should().BeNull();
    }
}
