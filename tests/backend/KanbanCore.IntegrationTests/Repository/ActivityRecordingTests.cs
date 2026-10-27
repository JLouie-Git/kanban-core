using FluentAssertions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class ActivityRecordingTests(PostgresContainerFixture postgres) : IntegrationTestBase(postgres)
{
    [Fact]
    public async Task Record_StagesIndividualActivitiesUntilCallerSavesBusinessChanges()
    {
        await using var db = CreateKanbanDbContext();
        var recorder = new ActivityRecorder(new ActivityRepository(db), TimeProvider.System);
        var project = new Project("Project", "Description", "owner");
        db.Projects.Add(project);
        var snapshot = new ActivityEntitySnapshot(project.Id.ToString(), project.Name, project.Description);
        var first = recorder.Record(new(ActivityEventType.ProjectCreated, snapshot, "owner", snapshot));
        var second = recorder.Record(new(ActivityEventType.UserAccountPasswordChanged, new("missing-account"), null,
            FieldChanges: [new("PasswordHash", "old-secret", "new-secret")]));

        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.Projects.CountAsync()).Should().Be(0);

        await db.SaveChangesAsync();

        (await observer.Projects.CountAsync()).Should().Be(1);
        var persisted = await observer.Activities.AsNoTracking().ToListAsync();
        persisted.Should().BeEquivalentTo(new[] { first, second }, options => options
            .Using<DateTime>(context => context.Subject.Should().BeCloseTo(context.Expectation, TimeSpan.FromMicroseconds(1)))
            .WhenTypeIs<DateTime>());
        persisted.Single(activity => activity.Id == second.Id).FieldChanges.Should().BeEmpty();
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SaveChanges_RejectsHistoryUpdatesAndDeletes(bool delete, bool saveAsync)
    {
        await using var db = CreateKanbanDbContext();
        var activity = new ActivityRecorder(new ActivityRepository(db), TimeProvider.System)
            .Record(new(ActivityEventType.UserAccountCreated, new("subject"), null));
        await db.SaveChangesAsync();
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
