using System.Data.Common;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Statuses;
using KanbanCore.Application.Features.Statuses.ActiveState;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Statuses.Delete;
using KanbanCore.Application.Features.Statuses.Reorder;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class StatusActivityTests : IntegrationTestBase
{
    public StatusActivityTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData("distinct name")]
    [InlineData("duplicate name")]
    [InlineData("inactive project")]
    [InlineData("renamed project")]
    public async Task ConcurrentCreation_RetriesWithFreshOrderingAccessAndHistory(string competingChange)
    {
        Guid boardId;
        await using (var seed = CreateKanbanDbContext())
            boardId = (await SeedAsync(seed)).BoardId;

        var gate = new BeforeStatusAllocation(async () => {
            await using var competing = CreateKanbanDbContext();
            var name = competingChange == "duplicate name" ? " new STATUS " : "Other status";
            await new CreateStatusHandler(new BoardRepository(competing), new StatusRepository(competing),
                new CurrentUser("owner"), new Notifier(), Recorder(competing), new KanbanUnitOfWork(competing))
                .HandleAsync(boardId, new(name), default);
            var project = await competing.Projects.SingleAsync();
            if (competingChange == "inactive project")
                project.Deactivate();
            if (competingChange == "renamed project")
                project.UpdateInfo("Renamed project", project.Description, null, null);
            await competing.SaveChangesAsync();
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure())
            .AddInterceptors(gate).Options;
        await using var db = new KanbanDbContext(options);
        var notifier = new Notifier();
        var handler = new CreateStatusHandler(new BoardRepository(db), new StatusRepository(db),
            new CurrentUser("owner"), notifier, Recorder(db), new KanbanUnitOfWork(db));
        var create = () => handler.HandleAsync(boardId, new("New status", StatusOutcome.Completed), default);
        var rejected = competingChange is "duplicate name" or "inactive project";
        if (rejected)
            await create.Should().ThrowAsync<ConflictException>();
        else {
            var created = await create();
            created.Order.Should().Be(5);
        }

        gate.Attempts.Should().Be(1);
        db.ChangeTracker.HasChanges().Should().BeFalse();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Statuses.OrderBy(s => s.Order).Select(s => s.Order).ToListAsync())
            .Should().Equal(Enumerable.Range(1, rejected ? 4 : 5));
        var activities = await observer.Activities.ToListAsync();
        activities.Should().HaveCount(rejected ? 1 : 2);
        activities.Should().OnlyContain(a => a.EventType == ActivityEventType.StatusCreated);
        notifier.Count.Should().Be(rejected ? 0 : 1);
        if (!rejected) {
            var original = activities.Single(a => a.Entity.Name == "New status");
            original.Project!.Name.Should().Be(competingChange == "renamed project" ? "Renamed project" : "Project");
            original.FieldChanges.Single(c => c.FieldName == "Order").NewValue.Should().Be("5");
            original.FieldChanges.Single(c => c.FieldName == "Outcome").NewValue.Should().Be("Completed");
        }
    }

    [Fact]
    public async Task ConcurrentCreation_StopsAfterBoundedRetries_WithoutAbandonedHistory()
    {
        Guid boardId;
        await using (var seed = CreateKanbanDbContext())
            boardId = (await SeedAsync(seed)).BoardId;
        var count = 0;
        var gate = new BeforeStatusAllocation(async () => {
            await using var competing = CreateKanbanDbContext();
            var status = new Status(boardId, $"Competing {++count}");
            var repository = new StatusRepository(competing);
            await repository.AddAsync(status, default);
            await repository.SaveChangesAsync(default);
        }, repeat: true);
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure())
            .AddInterceptors(gate).Options;
        await using var db = new KanbanDbContext(options);
        var notifier = new Notifier();
        var handler = new CreateStatusHandler(new BoardRepository(db), new StatusRepository(db),
            new CurrentUser("owner"), notifier, Recorder(db), new KanbanUnitOfWork(db));
        var create = () => handler.HandleAsync(boardId, new("New status"), default);
        await create.Should().ThrowAsync<ConcurrencyException>().WithMessage("Status order was modified by another user.");
        gate.Attempts.Should().Be(KanbanCore.Application.Common.Constants.Constants.MaxStatusCreateAttempts);
        db.ChangeTracker.Entries().Should().BeEmpty();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Statuses.AnyAsync(s => s.Name == "New status")).Should().BeFalse();
        (await observer.Activities.CountAsync()).Should().Be(0);
        notifier.Count.Should().Be(0);
    }

    [Fact]
    public async Task Creation_RecordsOriginalContext_IndependentlyOfLaterRenamesAndDeletion()
    {
        await using var db = CreateKanbanDbContext();
        var status = await SeedAsync(db);
        await OperateAsync(db, status, "create");
        var created = await db.Statuses.SingleAsync(c => c.Name == "New status");
        created.Rename("Later name");
        var board = await db.Boards.SingleAsync();
        board.UpdateInfo("Later board", null, null, null);
        var project = await db.Projects.SingleAsync();
        project.UpdateInfo("Later project", project.Description, null, null);
        await db.SaveChangesAsync();
        await db.Statuses.Where(c => c.Id == created.Id).ExecuteDeleteAsync();

        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.StatusCreated);
        activity.Entity.Id.Should().Be(created.Id.ToString());
        activity.Entity.Name.Should().Be("New status");
        activity.Project!.Name.Should().Be("Project");
        activity.Board!.Name.Should().Be("Board");
        activity.BoardId.Should().Be(status.BoardId);
        activity.ActorUserId.Should().Be("owner");
        activity.OccurredAt.Kind.Should().Be(DateTimeKind.Utc);
        activity.FieldChanges.Should().HaveCount(3);
        activity.FieldChanges.Single(c => c.FieldName == "Outcome").NewValue.Should().Be("None");
        activity.FieldChanges.Single(c => c.FieldName == "Order").NewValue.Should().Be("4");
    }

    [Fact]
    public async Task Renaming_RecordsPreviousAndNewNames_AndPreservesHistoricalNames()
    {
        await using var db = CreateKanbanDbContext();
        var status = await SeedAsync(db);
        await OperateAsync(db, status, "update");
        var firstId = (await db.Activities.SingleAsync()).Id;
        db.ChangeTracker.Clear();
        var current = await db.Statuses.SingleAsync(c => c.Id == status.Id);
        await using var identity = CreateAppDbContext();
        await new UpdateStatusHandler(new StatusRepository(db), new CurrentUser("owner"), new Notifier(), new TaskRepository(db, identity),
            Recorder(db), new KanbanUnitOfWork(db))
            .HandleAsync(current.BoardId, current.Id, new("Second name", current.Version), default);

        await using var observer = CreateKanbanDbContext();
        var first = await observer.Activities.SingleAsync(a => a.Id == firstId);
        first.EventType.Should().Be(ActivityEventType.StatusUpdated);
        first.Entity.Name.Should().Be("New status");
        var change = first.FieldChanges.Should().ContainSingle().Subject;
        change.FieldName.Should().Be("Name");
        change.OldValue.Should().Be("First");
        change.NewValue.Should().Be("New status");
        var second = await observer.Activities.SingleAsync(a => a.Id != firstId);
        second.FieldChanges.Should().ContainSingle().Which.OldValue.Should().Be("New status");
    }

    [Theory]
    [InlineData("deactivate", ActivityEventType.StatusDeactivated, "True", "False")]
    [InlineData("restore", ActivityEventType.StatusRestored, "False", "True")]
    public async Task Lifecycle_RecordsOneStateChange(string operation, ActivityEventType eventType, string oldValue, string newValue)
    {
        await using var db = CreateKanbanDbContext();
        var status = await SeedAsync(db, operation == "restore");
        await OperateAsync(db, status, operation);
        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(eventType);
        activity.Entity.Name.Should().Be("First");
        var change = activity.FieldChanges.Should().ContainSingle().Subject;
        change.FieldName.Should().Be("IsActive");
        change.OldValue.Should().Be(oldValue);
        change.NewValue.Should().Be(newValue);
        (await observer.Statuses.SingleAsync(c => c.Id == status.Id)).IsActive.Should().Be(bool.Parse(newValue));
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(3, 1)]
    [InlineData(1, 99)]
    public async Task Reorder_RecordsOnlyTheIntendedMove_WithCompleteBeforeAndAfterOrder(int source, int target)
    {
        await using var db = CreateKanbanDbContext();
        await SeedAsync(db);
        var statuses = await db.Statuses.AsNoTracking().OrderBy(c => c.Order).ToListAsync();
        var moved = statuses.Single(c => c.Order == source);
        var expected = statuses.Select(c => c.Id).ToList();
        expected.Remove(moved.Id);
        expected.Insert(Math.Min(target, 3) - 1, moved.Id);
        var notifier = new Notifier();
        await new ReorderStatusHandler(new StatusRepository(db), new CurrentUser("owner"), notifier,
            Recorder(db), new KanbanUnitOfWork(db))
            .HandleAsync(moved.BoardId, moved.Id, new(target, moved.Version), default);

        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.StatusReordered);
        activity.Entity.Id.Should().Be(moved.Id.ToString());
        activity.Entity.Name.Should().Be(moved.Name);
        activity.FieldChanges.Should().HaveCount(2);
        var position = activity.FieldChanges.Single(c => c.FieldName == "Order");
        position.OldValue.Should().Be(source.ToString());
        position.NewValue.Should().Be(Math.Min(target, 3).ToString());
        var context = activity.FieldChanges.Single(c => c.FieldName == "StatusOrder");
        var before = JsonSerializer.Deserialize<StatusOrderSnapshot[]>(context.OldValue!)!;
        var after = JsonSerializer.Deserialize<StatusOrderSnapshot[]>(context.NewValue!)!;
        before.Select(c => c.Id).Should().Equal(statuses.Select(c => c.Id));
        before.Select(c => c.Name).Should().Equal("First", "Second", "Third");
        before.Select(c => c.Outcome).Should().Equal(statuses.Select(c => c.Outcome));
        after.Select(c => c.Id).Should().Equal(expected);
        after.Select(c => c.Order).Should().Equal(1, 2, 3);
        (await observer.Statuses.OrderBy(c => c.Order).Select(c => c.Id).ToListAsync()).Should().Equal(expected);
        notifier.Count.Should().Be(1);

        var renamed = await observer.Statuses.SingleAsync(c => c.Id == moved.Id);
        renamed.Rename("Later name");
        await observer.SaveChangesAsync();
        observer.ChangeTracker.Clear();
        (await observer.Activities.SingleAsync()).FieldChanges.Single(c => c.FieldName == "StatusOrder")
            .NewValue.Should().Be(context.NewValue);
    }

    [Theory]
    [InlineData("update")]
    [InlineData("deactivate")]
    [InlineData("restore")]
    [InlineData("reorder")]
    [InlineData("clamped reorder")]
    public async Task EffectiveNoOp_LeavesNoHistoryOrVersionChanges(string operation)
    {
        await using var db = CreateKanbanDbContext();
        var status = await SeedAsync(db, operation == "deactivate");
        if (operation == "clamped reorder")
            status = await db.Statuses.AsNoTracking().SingleAsync(c => c.Order == 3);
        var act = () => OperateAsync(db, status, operation, noOp: true);
        if (operation == "update")
            await act.Should().ThrowAsync<InvalidInputException>();
        else if (operation is "deactivate" or "restore")
            await act.Should().ThrowAsync<ConflictException>();
        else
            await act();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.Statuses.SingleAsync(c => c.Id == status.Id)).Version.Should().Be(status.Version);
    }

    [Fact]
    public async Task Deletion_RecordsOneEvent_AndPreservesRemainingPositions()
    {
        await using var db = CreateKanbanDbContext();
        var status = await SeedAsync(db, inactive: true);
        await OperateAsync(db, status, "delete");
        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.StatusDeleted);
        activity.Entity.Id.Should().Be(status.Id.ToString());
        activity.Entity.Name.Should().Be("First");
        activity.FieldChanges.Should().BeEmpty();
        (await observer.Statuses.OrderBy(c => c.Order).Select(c => c.Order).ToListAsync()).Should().Equal(2, 3);
    }

    [Theory]
    [InlineData(StatusOutcome.None, StatusOutcome.Completed)]
    [InlineData(StatusOutcome.Completed, StatusOutcome.Cancelled)]
    [InlineData(StatusOutcome.Cancelled, StatusOutcome.Rejected)]
    [InlineData(StatusOutcome.Rejected, StatusOutcome.None)]
    public async Task OutcomeChange_RecordsOnlyChangedFields_AndPreservesSnapshots(StatusOutcome previous, StatusOutcome next)
    {
        await using var db = CreateKanbanDbContext();
        var status = await SeedAsync(db);
        var current = await db.Statuses.SingleAsync(s => s.Id == status.Id);
        current.SetOutcome(previous);
        await new StatusRepository(db).SaveChangesAsync(default);
        await using var identity = CreateAppDbContext();
        var handler = new UpdateStatusHandler(new StatusRepository(db), new CurrentUser("owner"), new Notifier(),
            new TaskRepository(db, identity), Recorder(db), new KanbanUnitOfWork(db));
        await handler.HandleAsync(status.BoardId, status.Id, new(" First ", current.Version, next), default);
        var firstId = (await db.Activities.SingleAsync()).Id;
        await handler.HandleAsync(status.BoardId, status.Id, new("Renamed", current.Version, previous), default);

        await using var observer = CreateKanbanDbContext();
        var first = await observer.Activities.SingleAsync(a => a.Id == firstId);
        first.Entity.Name.Should().Be("First");
        first.EventType.Should().Be(ActivityEventType.StatusUpdated);
        var change = first.FieldChanges.Should().ContainSingle().Subject;
        change.FieldName.Should().Be("Outcome");
        change.OldValue.Should().Be(previous.ToString());
        change.NewValue.Should().Be(next.ToString());
        var combined = await observer.Activities.SingleAsync(a => a.Id != firstId);
        combined.Entity.Name.Should().Be("Renamed");
        combined.FieldChanges.Should().HaveCount(2);
        combined.FieldChanges.Single(c => c.FieldName == "Name").OldValue.Should().Be("First");
        combined.FieldChanges.Single(c => c.FieldName == "Outcome").OldValue.Should().Be(next.ToString());
        combined.FieldChanges.Single(c => c.FieldName == "Outcome").NewValue.Should().Be(previous.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NormalizationWithoutLogicalMove_ProducesNoHistory_EvenAfterUncertainCommit(bool committed)
    {
        var failure = new UncertainCommit(committed);
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        var first = await SeedAsync(db);
        await db.Statuses.Where(s => s.Id == first.Id).ExecuteDeleteAsync();
        var status = await db.Statuses.AsNoTracking().SingleAsync(s => s.Order == 2);
        failure.Enabled = true;
        await new ReorderStatusHandler(new StatusRepository(db), new CurrentUser("owner"), new Notifier(),
            Recorder(db), new KanbanUnitOfWork(db)).HandleAsync(status.BoardId, status.Id, new(1, status.Version), default);
        await using var observer = CreateKanbanDbContext();
        failure.FaultInjected.Should().BeTrue();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.Statuses.OrderBy(s => s.Order).Select(s => s.Order).ToListAsync()).Should().Equal(1, 2);
    }

    [Fact]
    public async Task CallerOwnedTransaction_IsRejectedBeforeReorderWrites()
    {
        await using var db = CreateKanbanDbContext();
        var status = await SeedAsync(db);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var act = () => new StatusRepository(db).ReorderAsync(status, 3, status.Version, default);
        await act.Should().ThrowAsync<InvalidOperationException>();
        await transaction.CommitAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Statuses.OrderBy(s => s.Order).Select(s => s.Name).ToListAsync())
            .Should().Equal("First", "Second", "Third");
        (await observer.Activities.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    [InlineData("deactivate")]
    [InlineData("restore")]
    [InlineData("reorder")]
    [InlineData("delete")]
    public async Task ActivityFailure_RollsBackEntireOperation_IncludingInternalPositionChanges(string operation)
    {
        await using var db = CreateKanbanDbContext();
        var status = await SeedAsync(db, operation is "restore" or "delete");
        var recorder = Recorder(db);
        var id = Guid.NewGuid();
        recorder.Record(new(ActivityEventType.UserAccountCreated, new("account"), null, ActivityId: id));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var notifier = new Notifier();
        var act = () => OperateAsync(db, status, operation, recorder: new DuplicateRecorder(recorder, id), notifier: notifier);
        if (operation is "deactivate" or "restore" or "delete")
            await act.Should().ThrowAsync<ConflictException>();
        else
            await act.Should().ThrowAsync<DbUpdateException>();
        db.ChangeTracker.Entries().Should().BeEmpty();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.SingleAsync()).Id.Should().Be(id);
        var statuses = await observer.Statuses.OrderBy(c => c.Order).ToListAsync();
        statuses.Select(c => c.Name).Should().Equal("First", "Second", "Third");
        statuses.Select(c => c.Order).Should().Equal(1, 2, 3);
        statuses[0].IsActive.Should().Be(status.IsActive);
        statuses[0].Version.Should().Be(status.Version);
        notifier.Count.Should().Be(0);
    }

    [Theory]
    [InlineData("create", "unauthorized")]
    [InlineData("update", "unauthorized")]
    [InlineData("deactivate", "unauthorized")]
    [InlineData("restore", "unauthorized")]
    [InlineData("reorder", "unauthorized")]
    [InlineData("delete", "unauthorized")]
    [InlineData("create", "inactive board")]
    [InlineData("update", "inactive board")]
    [InlineData("reorder", "inactive board")]
    [InlineData("create", "duplicate")]
    [InlineData("update", "duplicate")]
    [InlineData("update", "stale version")]
    [InlineData("deactivate", "stale version")]
    [InlineData("restore", "stale version")]
    [InlineData("reorder", "stale version")]
    [InlineData("delete", "stale version")]
    [InlineData("delete", "active status")]
    public async Task FailedOperation_LeavesNoHistoryOrStatusChanges(string operation, string failure)
    {
        await using var db = CreateKanbanDbContext();
        var status = await SeedAsync(db, (operation is "restore" or "delete") && failure != "active status");
        if (failure == "inactive board")
            (await db.Boards.SingleAsync()).Deactivate();
        if (failure == "duplicate")
            db.Statuses.Add(new Status(status.BoardId, "New status"));
        if (failure == "stale version")
            (await db.Statuses.SingleAsync(c => c.Id == status.Id)).Rename("Competing name");
        await new StatusRepository(db).SaveChangesAsync(default);
        db.ChangeTracker.Clear();
        var expected = await db.Statuses.AsNoTracking().OrderBy(c => c.Order)
            .Select(c => new { c.Id, c.Name, c.Order, c.IsActive, c.Version }).ToListAsync();
        var notifier = new Notifier();
        var act = () => OperateAsync(db, status, operation, actor: failure == "unauthorized" ? "other" : "owner", notifier: notifier);
        if (failure == "stale version")
            await act.Should().ThrowAsync<ConcurrencyException>();
        else if (failure == "unauthorized")
            await act.Should().ThrowAsync<NotFoundException>();
        else
            await act.Should().ThrowAsync<ConflictException>();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.Statuses.OrderBy(c => c.Order).Select(c => new { c.Id, c.Name, c.Order, c.IsActive, c.Version }).ToListAsync())
            .Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
        notifier.Count.Should().Be(0);
    }

    [Theory]
    [InlineData("create", false)]
    [InlineData("create", true)]
    [InlineData("update", false)]
    [InlineData("update", true)]
    [InlineData("deactivate", false)]
    [InlineData("deactivate", true)]
    [InlineData("restore", false)]
    [InlineData("restore", true)]
    [InlineData("reorder", false)]
    [InlineData("reorder", true)]
    [InlineData("delete", false)]
    [InlineData("delete", true)]
    public async Task UncertainCommit_RetriesOrVerifiesExactlyOneActivity(string operation, bool committed)
    {
        var failure = new UncertainCommit(committed);
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        var status = await SeedAsync(db, operation is "restore" or "delete");
        failure.Enabled = true;
        var notifier = new Notifier();
        await OperateAsync(db, status, operation, notifier: notifier);
        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(1);
        var expectedCount = 3;
        if (operation == "create")
            expectedCount = 4;
        else if (operation == "delete")
            expectedCount = 2;
        (await observer.Statuses.CountAsync()).Should().Be(expectedCount);
        if (operation == "reorder")
            (await observer.Statuses.OrderBy(c => c.Order).Select(c => c.Name).ToListAsync()).Should().Equal("Second", "Third", "First");
        notifier.Count.Should().Be(1);
    }

    [Fact]
    public async Task InternalPositionChanges_ProduceNoActivity()
    {
        await using var db = CreateKanbanDbContext();
        var status = await SeedAsync(db);
        var repository = new StatusRepository(db);
        var current = await repository.GetOwnedStatusWithBoardAsync(status.Id, "owner", default);
        await repository.ReorderAsync(current!, 3, status.Version, default);
        (await db.Activities.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("create", false)]
    [InlineData("create", true)]
    [InlineData("reorder", false)]
    [InlineData("reorder", true)]
    [InlineData("delete", false)]
    [InlineData("delete", true)]
    public async Task Retry_RefreshesHistoricalContext_AndRechecksAccess(string operation, bool deactivateProject)
    {
        var failure = new UncertainCommit(false, async () => {
            await using var competing = CreateKanbanDbContext();
            var project = await competing.Projects.SingleAsync();
            project.UpdateInfo("Renamed project", project.Description, null, null);
            if (deactivateProject)
                project.Deactivate();
            await competing.SaveChangesAsync();
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        var status = await SeedAsync(db, operation == "delete");
        failure.Enabled = true;
        var notifier = new Notifier();
        var act = () => OperateAsync(db, status, operation, notifier: notifier);
        if (deactivateProject)
            await act.Should().ThrowAsync<ConflictException>();
        else
            await act();

        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        if (deactivateProject) {
            (await observer.Activities.CountAsync()).Should().Be(0);
            (await observer.Statuses.OrderBy(c => c.Order).Select(c => c.Name).ToListAsync())
                .Should().Equal("First", "Second", "Third");
            notifier.Count.Should().Be(0);
        } else {
            (await observer.Activities.SingleAsync()).Project!.Name.Should().Be("Renamed project");
            notifier.Count.Should().Be(1);
        }
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    [InlineData("deactivate")]
    [InlineData("restore")]
    [InlineData("reorder")]
    [InlineData("delete")]
    public async Task LostCommitAcknowledgement_VerifiesActivityAfterAccessIsLost(string operation)
    {
        var failure = new UncertainCommit(true, async () => {
            await using var competing = CreateKanbanDbContext();
            (await competing.Projects.SingleAsync()).Deactivate();
            await competing.SaveChangesAsync();
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        var status = await SeedAsync(db, operation is "restore" or "delete");
        failure.Enabled = true;
        var notifier = new Notifier();
        await OperateAsync(db, status, operation, notifier: notifier);

        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(1);
        (await observer.Projects.SingleAsync()).IsActive.Should().BeFalse();
        notifier.Count.Should().Be(1);
    }

    private static ActivityRecorder Recorder(KanbanDbContext db) => new(new ActivityRepository(db), TimeProvider.System);

    private async Task OperateAsync(KanbanDbContext db, Status status, string operation, string actor = "owner",
        IActivityRecorder? recorder = null, Notifier? notifier = null, bool noOp = false)
    {
        await using var identity = CreateAppDbContext();
        var repository = new StatusRepository(db);
        var user = new CurrentUser(actor);
        recorder ??= Recorder(db);
        notifier ??= new Notifier();
        var unitOfWork = new KanbanUnitOfWork(db);
        switch (operation) {
            case "create":
                await new CreateStatusHandler(new BoardRepository(db), repository, user, notifier, recorder, unitOfWork)
                    .HandleAsync(status.BoardId, new(" New status "), default);
                break;
            case "update":
                await new UpdateStatusHandler(repository, user, notifier, new TaskRepository(db, identity), recorder, unitOfWork)
                    .HandleAsync(status.BoardId, status.Id, new(noOp ? " First " : " New status ", status.Version), default);
                break;
            case "deactivate":
            case "restore":
                await new UpdateStatusActiveStateHandler(repository, user, notifier, recorder, unitOfWork)
                    .HandleAsync(status.BoardId, status.Id, new(operation == "restore", status.Version), default);
                break;
            case "reorder":
            case "clamped reorder":
                var order = 3;
                if (operation == "clamped reorder")
                    order = 99;
                else if (noOp)
                    order = status.Order;
                await new ReorderStatusHandler(repository, user, notifier, recorder, unitOfWork)
                    .HandleAsync(status.BoardId, status.Id, new(order, status.Version), default);
                break;
            case "delete":
                await new DeleteStatusHandler(repository, user, notifier, recorder, unitOfWork)
                    .HandleAsync(status.BoardId, status.Id, status.Version, default);
                break;
            default:
                throw new ArgumentException(nameof(operation));
        }
    }

    private static async Task<Status> SeedAsync(KanbanDbContext db, bool inactive = false)
    {
        var project = new Project("Project", "Description", "owner");
        var board = new Board(project.Id, "Board");
        var first = board.AddStatus("First");
        first.SetActiveState(!inactive);
        board.AddStatus("Second");
        board.AddStatus("Third");
        db.AddRange(project, board);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return first;
    }

    private sealed class CurrentUser : ICurrentUser
    {
        private readonly string _userId;

        public CurrentUser(string userId)
        {
            _userId = userId;
        }

        public string UserId => _userId;
    }

    private sealed class Notifier : IBoardChangeNotifier
    {
        public Task NotifyAsync(KanbanCore.Application.Features.Boards.BoardResourceChanged notification, CancellationToken ct) => Task.CompletedTask;

        public Task NotifyAsync(KanbanCore.Application.Features.Tasks.BoardTasksChanged notification, CancellationToken ct) => Task.CompletedTask;
        public Task NotifyAsync(KanbanCore.Application.Features.TaskComments.TaskCommentsChanged notification, CancellationToken ct) => Task.CompletedTask;
        public Task NotifyAsync(KanbanCore.Application.Features.Columns.BoardColumnsChanged notification, CancellationToken ct) => Task.CompletedTask;
        public int Count { get; private set; }
        public Task NotifyAsync(BoardStatusesChanged notification, CancellationToken ct)
        {
            Count++;
            return Task.CompletedTask;
        }
    }

    private sealed class DuplicateRecorder : IActivityRecorder
    {
        private readonly IActivityRecorder _recorder;
        private readonly Guid _id;

        public DuplicateRecorder(IActivityRecorder recorder, Guid id)
        {
            _recorder = recorder;
            _id = id;
        }

        public void Record(RecordActivityRequest request) => _recorder.Record(request with { ActivityId = _id });
        public Task<bool> IsRecordedAsync(Guid activityId, CancellationToken ct) => _recorder.IsRecordedAsync(activityId, ct);
    }

    private sealed class BeforeStatusAllocation : DbCommandInterceptor
    {
        private readonly Func<Task> _compete;
        private readonly bool _repeat;

        public BeforeStatusAllocation(Func<Task> compete, bool repeat = false)
        {
            _compete = compete;
            _repeat = repeat;
        }

        public int Attempts { get; private set; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            // Commit a competing insert after the snapshot read and before the allocation lock.
            if ((Attempts == 0 || _repeat) && command.CommandText.Contains("FROM \"Boards\"") &&
                command.CommandText.Contains("FOR UPDATE")) {
                Attempts++;
                await _compete();
            }
            return result;
        }
    }

    private sealed class UncertainCommit : DbTransactionInterceptor
    {
        private readonly bool _committed;
        private readonly Func<Task>? _afterFailure;

        public UncertainCommit(bool committed, Func<Task>? afterFailure = null)
        {
            _committed = committed;
            _afterFailure = afterFailure;
        }

        public bool Enabled { get; set; }
        public bool FaultInjected { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Enabled && !FaultInjected && !_committed) {
                FaultInjected = true;
                await transaction.RollbackAsync(cancellationToken);
                if (_afterFailure is not null)
                    await _afterFailure();
                throw new NpgsqlException("Simulated failed commit.", new IOException());
            }
            return result;
        }

        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Enabled && !FaultInjected && _committed) {
                FaultInjected = true;
                if (_afterFailure is not null)
                    await _afterFailure();
                throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
            }
        }
    }
}
