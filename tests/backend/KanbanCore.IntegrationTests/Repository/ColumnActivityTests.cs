using System.Data.Common;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Columns;
using KanbanCore.Application.Features.Columns.ActiveState;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.Columns.Delete;
using KanbanCore.Application.Features.Columns.Reorder;
using KanbanCore.Application.Features.Columns.Update;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class ColumnActivityTests : IntegrationTestBase
{
    public ColumnActivityTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task Creation_RecordsOriginalContext_IndependentlyOfLaterRenamesAndDeletion()
    {
        await using var db = CreateKanbanDbContext();
        var column = await SeedAsync(db);
        await OperateAsync(db, column, "create");
        var created = await db.Columns.SingleAsync(c => c.Name == "New column");
        created.Rename("Later name");
        var board = await db.Boards.SingleAsync();
        board.UpdateInfo("Later board", null, null, null);
        var project = await db.Projects.SingleAsync();
        project.UpdateInfo("Later project", project.Description, null, null);
        await db.SaveChangesAsync();
        await db.Columns.Where(c => c.Id == created.Id).ExecuteDeleteAsync();

        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.ColumnCreated);
        activity.Entity.Id.Should().Be(created.Id.ToString());
        activity.Entity.Name.Should().Be("New column");
        activity.Project!.Name.Should().Be("Project");
        activity.Board!.Name.Should().Be("Board");
        activity.BoardId.Should().Be(column.BoardId);
        activity.ActorUserId.Should().Be("owner");
        activity.OccurredAt.Kind.Should().Be(DateTimeKind.Utc);
        activity.FieldChanges.Should().BeEmpty();
    }

    [Fact]
    public async Task Renaming_RecordsPreviousAndNewNames_AndPreservesHistoricalNames()
    {
        await using var db = CreateKanbanDbContext();
        var column = await SeedAsync(db);
        await OperateAsync(db, column, "update");
        var firstId = (await db.Activities.SingleAsync()).Id;
        db.ChangeTracker.Clear();
        var current = await db.Columns.SingleAsync(c => c.Id == column.Id);
        await new UpdateColumnHandler(new ColumnRepository(db), new CurrentUser("owner"), new Notifier(),
            Recorder(db), new KanbanUnitOfWork(db))
            .HandleAsync(current.BoardId, current.Id, new("Second name", current.Version), default);

        await using var observer = CreateKanbanDbContext();
        var first = await observer.Activities.SingleAsync(a => a.Id == firstId);
        first.EventType.Should().Be(ActivityEventType.ColumnUpdated);
        first.Entity.Name.Should().Be("New column");
        var change = first.FieldChanges.Should().ContainSingle().Subject;
        change.FieldName.Should().Be("Name");
        change.OldValue.Should().Be("First");
        change.NewValue.Should().Be("New column");
        var second = await observer.Activities.SingleAsync(a => a.Id != firstId);
        second.FieldChanges.Should().ContainSingle().Which.OldValue.Should().Be("New column");
    }

    [Theory]
    [InlineData("deactivate", ActivityEventType.ColumnDeactivated, "True", "False")]
    [InlineData("restore", ActivityEventType.ColumnRestored, "False", "True")]
    public async Task Lifecycle_RecordsOneStateChange(string operation, ActivityEventType eventType, string oldValue, string newValue)
    {
        await using var db = CreateKanbanDbContext();
        var column = await SeedAsync(db, operation == "restore");
        await OperateAsync(db, column, operation);
        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(eventType);
        activity.Entity.Name.Should().Be("First");
        var change = activity.FieldChanges.Should().ContainSingle().Subject;
        change.FieldName.Should().Be("IsActive");
        change.OldValue.Should().Be(oldValue);
        change.NewValue.Should().Be(newValue);
        (await observer.Columns.SingleAsync(c => c.Id == column.Id)).IsActive.Should().Be(bool.Parse(newValue));
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(3, 1)]
    [InlineData(1, 99)]
    public async Task Reorder_RecordsOnlyTheIntendedMove_WithCompleteBeforeAndAfterOrder(int source, int target)
    {
        await using var db = CreateKanbanDbContext();
        await SeedAsync(db);
        var columns = await db.Columns.AsNoTracking().OrderBy(c => c.Order).ToListAsync();
        var moved = columns.Single(c => c.Order == source);
        var expected = columns.Select(c => c.Id).ToList();
        expected.Remove(moved.Id);
        expected.Insert(Math.Min(target, 3) - 1, moved.Id);
        var notifier = new Notifier();
        await new ReorderColumnHandler(new ColumnRepository(db), new CurrentUser("owner"), notifier,
            Recorder(db), new KanbanUnitOfWork(db))
            .HandleAsync(moved.BoardId, moved.Id, new(target, moved.Version), default);

        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.ColumnReordered);
        activity.Entity.Id.Should().Be(moved.Id.ToString());
        activity.Entity.Name.Should().Be(moved.Name);
        activity.FieldChanges.Should().HaveCount(2);
        var position = activity.FieldChanges.Single(c => c.FieldName == "Order");
        position.OldValue.Should().Be(source.ToString());
        position.NewValue.Should().Be(Math.Min(target, 3).ToString());
        var context = activity.FieldChanges.Single(c => c.FieldName == "ColumnOrder");
        var before = JsonSerializer.Deserialize<ColumnOrderSnapshot[]>(context.OldValue!)!;
        var after = JsonSerializer.Deserialize<ColumnOrderSnapshot[]>(context.NewValue!)!;
        before.Select(c => c.Id).Should().Equal(columns.Select(c => c.Id));
        before.Select(c => c.Name).Should().Equal("First", "Second", "Third");
        after.Select(c => c.Id).Should().Equal(expected);
        after.Select(c => c.Order).Should().Equal(1, 2, 3);
        (await observer.Columns.OrderBy(c => c.Order).Select(c => c.Id).ToListAsync()).Should().Equal(expected);
        notifier.Count.Should().Be(1);

        var renamed = await observer.Columns.SingleAsync(c => c.Id == moved.Id);
        renamed.Rename("Later name");
        await observer.SaveChangesAsync();
        observer.ChangeTracker.Clear();
        (await observer.Activities.SingleAsync()).FieldChanges.Single(c => c.FieldName == "ColumnOrder")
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
        var column = await SeedAsync(db, operation == "deactivate");
        if (operation == "clamped reorder")
            column = await db.Columns.AsNoTracking().SingleAsync(c => c.Order == 3);
        var act = () => OperateAsync(db, column, operation, noOp: true);
        if (operation == "update")
            await act.Should().ThrowAsync<InvalidInputException>();
        else if (operation is "deactivate" or "restore")
            await act.Should().ThrowAsync<ConflictException>();
        else
            await act();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.Columns.SingleAsync(c => c.Id == column.Id)).Version.Should().Be(column.Version);
    }

    [Fact]
    public async Task Deletion_RecordsOneEvent_WithoutLoggingCompaction()
    {
        await using var db = CreateKanbanDbContext();
        var column = await SeedAsync(db, inactive: true);
        await OperateAsync(db, column, "delete");
        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.ColumnDeleted);
        activity.Entity.Id.Should().Be(column.Id.ToString());
        activity.Entity.Name.Should().Be("First");
        activity.FieldChanges.Should().BeEmpty();
        (await observer.Columns.OrderBy(c => c.Order).Select(c => c.Order).ToListAsync()).Should().Equal(1, 2);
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
        var column = await SeedAsync(db, operation is "restore" or "delete");
        var recorder = Recorder(db);
        var id = Guid.NewGuid();
        recorder.Record(new(ActivityEventType.UserAccountCreated, new("account"), null, ActivityId: id));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var notifier = new Notifier();
        var act = () => OperateAsync(db, column, operation, recorder: new DuplicateRecorder(recorder, id), notifier: notifier);
        await act.Should().ThrowAsync<ConflictException>();
        db.ChangeTracker.Entries().Should().BeEmpty();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.SingleAsync()).Id.Should().Be(id);
        var columns = await observer.Columns.OrderBy(c => c.Order).ToListAsync();
        columns.Select(c => c.Name).Should().Equal("First", "Second", "Third");
        columns.Select(c => c.Order).Should().Equal(1, 2, 3);
        columns[0].IsActive.Should().Be(column.IsActive);
        columns[0].Version.Should().Be(column.Version);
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
    [InlineData("delete", "active column")]
    public async Task FailedOperation_LeavesNoHistoryOrColumnChanges(string operation, string failure)
    {
        await using var db = CreateKanbanDbContext();
        var column = await SeedAsync(db, (operation is "restore" or "delete") && failure != "active column");
        if (failure == "inactive board")
            (await db.Boards.SingleAsync()).Deactivate();
        if (failure == "duplicate")
            db.Columns.Add(new Column(column.BoardId, "New column", 4));
        if (failure == "stale version")
            (await db.Columns.SingleAsync(c => c.Id == column.Id)).Rename("Competing name");
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var expected = await db.Columns.AsNoTracking().OrderBy(c => c.Order)
            .Select(c => new { c.Id, c.Name, c.Order, c.IsActive, c.Version }).ToListAsync();
        var notifier = new Notifier();
        var act = () => OperateAsync(db, column, operation, actor: failure == "unauthorized" ? "other" : "owner", notifier: notifier);
        if (failure == "stale version")
            await act.Should().ThrowAsync<ConcurrencyException>();
        else if (failure == "unauthorized")
            await act.Should().ThrowAsync<NotFoundException>();
        else
            await act.Should().ThrowAsync<ConflictException>();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.Columns.OrderBy(c => c.Order).Select(c => new { c.Id, c.Name, c.Order, c.IsActive, c.Version }).ToListAsync())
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
        var column = await SeedAsync(db, operation is "restore" or "delete");
        failure.Enabled = true;
        var notifier = new Notifier();
        await OperateAsync(db, column, operation, notifier: notifier);
        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(1);
        var expectedCount = 3;
        if (operation == "create")
            expectedCount = 4;
        else if (operation == "delete")
            expectedCount = 2;
        (await observer.Columns.CountAsync()).Should().Be(expectedCount);
        if (operation == "reorder")
            (await observer.Columns.OrderBy(c => c.Order).Select(c => c.Name).ToListAsync()).Should().Equal("Second", "Third", "First");
        notifier.Count.Should().Be(1);
    }

    [Fact]
    public async Task InternalPositionChanges_ProduceNoActivity()
    {
        await using var db = CreateKanbanDbContext();
        var column = await SeedAsync(db);
        var repository = new ColumnRepository(db);
        var current = await repository.GetOwnedColumnWithBoardAsync(column.Id, "owner", default);
        await repository.ReorderAsync(current!, 3, column.Version, default);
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
        var column = await SeedAsync(db, operation == "delete");
        failure.Enabled = true;
        var notifier = new Notifier();
        var act = () => OperateAsync(db, column, operation, notifier: notifier);
        if (deactivateProject)
            await act.Should().ThrowAsync<ConflictException>();
        else
            await act();

        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        if (deactivateProject) {
            (await observer.Activities.CountAsync()).Should().Be(0);
            (await observer.Columns.OrderBy(c => c.Order).Select(c => c.Name).ToListAsync())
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
        var column = await SeedAsync(db, operation is "restore" or "delete");
        failure.Enabled = true;
        var notifier = new Notifier();
        await OperateAsync(db, column, operation, notifier: notifier);

        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(1);
        (await observer.Projects.SingleAsync()).IsActive.Should().BeFalse();
        notifier.Count.Should().Be(1);
    }

    private static ActivityRecorder Recorder(KanbanDbContext db) => new(new ActivityRepository(db), TimeProvider.System);

    private static async Task OperateAsync(KanbanDbContext db, Column column, string operation, string actor = "owner",
        IActivityRecorder? recorder = null, Notifier? notifier = null, bool noOp = false)
    {
        var repository = new ColumnRepository(db);
        var user = new CurrentUser(actor);
        recorder ??= Recorder(db);
        notifier ??= new Notifier();
        var unitOfWork = new KanbanUnitOfWork(db);
        switch (operation) {
            case "create":
                await new CreateColumnHandler(new BoardRepository(db), repository, user, notifier, recorder, unitOfWork)
                    .HandleAsync(column.BoardId, new(" New column "), default);
                break;
            case "update":
                await new UpdateColumnHandler(repository, user, notifier, recorder, unitOfWork)
                    .HandleAsync(column.BoardId, column.Id, new(noOp ? " First " : " New column ", column.Version), default);
                break;
            case "deactivate":
            case "restore":
                await new UpdateColumnActiveStateHandler(repository, user, notifier, recorder, unitOfWork)
                    .HandleAsync(column.BoardId, column.Id, new(operation == "restore", column.Version), default);
                break;
            case "reorder":
            case "clamped reorder":
                var order = 3;
                if (operation == "clamped reorder")
                    order = 99;
                else if (noOp)
                    order = column.Order;
                await new ReorderColumnHandler(repository, user, notifier, recorder, unitOfWork)
                    .HandleAsync(column.BoardId, column.Id, new(order, column.Version), default);
                break;
            case "delete":
                await new DeleteColumnHandler(repository, user, notifier, recorder, unitOfWork)
                    .HandleAsync(column.BoardId, column.Id, column.Version, default);
                break;
            default:
                throw new ArgumentException(nameof(operation));
        }
    }

    private static async Task<Column> SeedAsync(KanbanDbContext db, bool inactive = false)
    {
        var project = new Project("Project", "Description", "owner");
        var board = new Board(project.Id, "Board");
        var first = board.AddColumn("First");
        first.SetActiveState(!inactive);
        board.AddColumn("Second");
        board.AddColumn("Third");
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
        public Task NotifyAsync(KanbanCore.Application.Features.Statuses.BoardStatusesChanged notification, CancellationToken ct) => Task.CompletedTask;
        public Task NotifyAsync(KanbanCore.Application.Features.Tasks.BoardTasksChanged notification, CancellationToken ct) => Task.CompletedTask;
        public Task NotifyAsync(KanbanCore.Application.Features.TaskComments.TaskCommentsChanged notification, CancellationToken ct) => Task.CompletedTask;
        public int Count { get; private set; }
        public Task NotifyAsync(BoardColumnsChanged notification, CancellationToken ct)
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
