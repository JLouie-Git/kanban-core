using System.Data.Common;
using System.Globalization;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Boards.Update;
using KanbanCore.Application.Features.Boards.Deactivate;
using KanbanCore.Application.Features.Boards.Reactivate;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class BoardActivityTests : IntegrationTestBase
{
    private AppDbContext? _identity;

    public BoardActivityTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    public override async Task DisposeAsync()
    {
        if (_identity is not null)
            await _identity.DisposeAsync();
    }

    [Fact]
    public async Task Creation_RecordsActorAndOriginalContext_AndSurvivesRenamingAndDeletion()
    {
        await using var db = CreateKanbanDbContext();
        var board = await SeedAsync(db);
        var response = await Creator(db).HandleAsync(board.ProjectId,
            new(" New board ", " Description ", DateTime.UtcNow.Date, DateTime.UtcNow.Date.AddDays(2)), default);

        var created = await db.Boards.SingleAsync(item => item.Id == response.Id);
        created.UpdateInfo("Renamed board", created.Description, created.StartDate, created.EndDate);
        var project = await db.Projects.SingleAsync();
        project.UpdateInfo("Renamed project", project.Description, null, null);
        await db.SaveChangesAsync();
        await db.Boards.Where(item => item.Id == response.Id).ExecuteDeleteAsync();

        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.BoardCreated);
        activity.ActorUserId.Should().Be("owner");
        activity.OccurredAt.Kind.Should().Be(DateTimeKind.Utc);
        activity.Entity.Name.Should().Be("New board");
        activity.Board!.Name.Should().Be("New board");
        activity.BoardId.Should().Be(response.Id);
        activity.ProjectId.Should().Be(board.ProjectId);
        activity.Project!.Name.Should().Be("Project");
        activity.Task.Should().BeNull();
        activity.FieldChanges.Should().BeEmpty();
        response.Description.Should().Be("Description");
    }

    [Theory]
    [InlineData("Name")]
    [InlineData("Description")]
    [InlineData("StartDate")]
    [InlineData("EndDate")]
    public async Task SingleFieldUpdate_RecordsOnlyTheMeaningfulChange(string field)
    {
        await using var db = CreateKanbanDbContext();
        var board = await SeedAsync(db);
        var request = Request(board);
        request = field switch {
            "Name" => request with { Name = " Renamed " },
            "Description" => request with { Description = " Description " },
            "StartDate" => request with { StartDate = DateTime.UtcNow.Date.AddDays(1).AddTicks(19) },
            "EndDate" => request with { EndDate = DateTime.UtcNow.Date.AddDays(3).AddTicks(19) },
            _ => throw new ArgumentException(nameof(field))
        };

        await Updater(db).HandleAsync(board.ProjectId, board.Id, request, default);
        await using var observer = CreateKanbanDbContext();
        var persisted = await observer.Boards.SingleAsync();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.BoardUpdated);
        activity.Board!.Name.Should().Be(persisted.Name);
        activity.Project!.Name.Should().Be("Project");
        var change = activity.FieldChanges.Should().ContainSingle().Subject;
        change.FieldName.Should().Be(field);
        switch (field) {
            case "Name":
                change.OldValue.Should().Be("Board");
                change.NewValue.Should().Be("Renamed");
                break;
            case "Description":
                change.OldValue.Should().BeNull();
                change.NewValue.Should().Be("Description");
                break;
            case "StartDate":
                change.OldValue.Should().Be(board.StartDate!.Value.ToString("O", CultureInfo.InvariantCulture));
                change.NewValue.Should().Be(persisted.StartDate!.Value.ToString("O", CultureInfo.InvariantCulture));
                break;
            case "EndDate":
                change.OldValue.Should().BeNull();
                change.NewValue.Should().Be(persisted.EndDate!.Value.ToString("O", CultureInfo.InvariantCulture));
                break;
        }
    }

    [Fact]
    public async Task CombinedUpdate_RecordsOneActivity_AndLaterRenamesPreserveOldSnapshots()
    {
        await using var db = CreateKanbanDbContext();
        var board = await SeedAsync(db);
        await Updater(db).HandleAsync(board.ProjectId, board.Id,
            new("First rename", "Description", DateTime.UtcNow.Date.AddDays(1), DateTime.UtcNow.Date.AddDays(2), board.Version), default);
        db.ChangeTracker.Clear();
        var firstActivityId = (await db.Activities.SingleAsync()).Id;
        var current = await db.Boards.SingleAsync();
        await Updater(db).HandleAsync(board.ProjectId, board.Id, Request(current) with { Name = "Second rename" }, default);

        await using var observer = CreateKanbanDbContext();
        var first = await observer.Activities.SingleAsync(item => item.Id == firstActivityId);
        first.Board!.Name.Should().Be("First rename");
        first.Entity.Name.Should().Be("First rename");
        first.FieldChanges.Should().HaveCount(4);
        first.FieldChanges.Single(change => change.FieldName == "Name").OldValue.Should().Be("Board");
        var second = await observer.Activities.SingleAsync(item => item.Id != firstActivityId);
        second.FieldChanges.Should().ContainSingle().Which.OldValue.Should().Be("First rename");
        second.Board!.Name.Should().Be("Second rename");
    }

    [Theory]
    [InlineData("deactivate", "True", "False", ActivityEventType.BoardDeactivated)]
    [InlineData("reactivate", "False", "True", ActivityEventType.BoardActivated)]
    public async Task Lifecycle_RecordsOneActiveStateChange(string operation, string previous, string current, ActivityEventType eventType)
    {
        await using var db = CreateKanbanDbContext();
        var board = await SeedAsync(db, operation == "reactivate");
        await OperateAsync(db, board, operation);

        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(eventType);
        activity.Board!.Name.Should().Be("Board");
        activity.Project!.Name.Should().Be("Project");
        var change = activity.FieldChanges.Should().ContainSingle().Subject;
        change.FieldName.Should().Be("IsActive");
        change.OldValue.Should().Be(previous);
        change.NewValue.Should().Be(current);
        var persisted = await observer.Boards.SingleAsync();
        persisted.IsActive.Should().Be(bool.Parse(current));
        persisted.DeactivatedAt.HasValue.Should().Be(!persisted.IsActive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EffectiveNoOp_ProducesNoActivity(bool subMicrosecondDifference)
    {
        await using var db = CreateKanbanDbContext();
        var board = await SeedAsync(db);
        var request = Request(board) with { Name = " Board " };
        if (subMicrosecondDifference)
            request = request with { StartDate = board.StartDate!.Value.AddTicks(1) };
        var update = () => Updater(db).HandleAsync(board.ProjectId, board.Id, request, default);
        await update.Should().ThrowAsync<InvalidInputException>().WithMessage("No changes detected.");
        await db.SaveChangesAsync();
        (await db.Activities.CountAsync()).Should().Be(0);
        (await db.Boards.AsNoTracking().SingleAsync()).Version.Should().Be(board.Version);
    }

    [Theory]
    [InlineData("create", "unauthorized")]
    [InlineData("update", "unauthorized")]
    [InlineData("deactivate", "unauthorized")]
    [InlineData("reactivate", "unauthorized")]
    [InlineData("create", "inactive project")]
    [InlineData("update", "inactive project")]
    [InlineData("deactivate", "inactive project")]
    [InlineData("reactivate", "inactive project")]
    [InlineData("create", "duplicate")]
    [InlineData("update", "duplicate")]
    [InlineData("update", "inactive board")]
    [InlineData("deactivate", "inactive board")]
    [InlineData("reactivate", "active board")]
    [InlineData("update", "stale version")]
    [InlineData("deactivate", "stale version")]
    [InlineData("reactivate", "stale version")]
    [InlineData("create", "invalid date")]
    [InlineData("update", "invalid date")]
    public async Task FailedOperation_LeavesNoActivityOrBoardChanges(string operation, string failure)
    {
        await using var db = CreateKanbanDbContext();
        var inactive = operation == "reactivate" && failure != "active board" || failure == "inactive board";
        var board = await SeedAsync(db, inactive);
        if (failure == "inactive project") {
            var project = await db.Projects.SingleAsync();
            project.Deactivate();
        }
        if (failure == "duplicate")
            db.Boards.Add(new Board(board.ProjectId, "New board"));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var count = await db.Boards.CountAsync();
        var version = board.Version;
        if (failure == "stale version") {
            var competing = await db.Boards.SingleAsync();
            competing.ReevaluateFinishedState([StatusOutcome.Completed]);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }

        var act = () => OperateAsync(db, board, operation, actor: failure == "unauthorized" ? "other" : "owner",
            invalidDate: failure == "invalid date");
        if (failure == "stale version")
            await act.Should().ThrowAsync<ConcurrencyException>().WithMessage("Board was modified by another user.");
        else if (failure == "unauthorized")
            await act.Should().ThrowAsync<NotFoundException>();
        else if (failure == "invalid date")
            await act.Should().ThrowAsync<ArgumentException>();
        else if (failure == "inactive board" && operation == "update")
            await act.Should().ThrowAsync<InvalidOperationException>();
        else
            await act.Should().ThrowAsync<ConflictException>();
        db.ChangeTracker.Entries().Should().BeEmpty();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.Boards.CountAsync()).Should().Be(count);
        var persisted = await observer.Boards.SingleAsync(item => item.Id == board.Id);
        persisted.Name.Should().Be("Board");
        persisted.IsActive.Should().Be(!inactive);
        if (failure != "stale version")
            persisted.Version.Should().Be(version);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    [InlineData("deactivate")]
    [InlineData("reactivate")]
    public async Task ActivityInsertFailure_RollsBackEntireOperation(string operation)
    {
        await using var db = CreateKanbanDbContext();
        var board = await SeedAsync(db, operation == "reactivate");
        var recorder = Recorder(db);
        var duplicateId = Guid.NewGuid();
        recorder.Record(new(ActivityEventType.UserAccountCreated, new("account"), null, ActivityId: duplicateId));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var fail = () => OperateAsync(db, board, operation, recorder: new DuplicateRecorder(recorder, duplicateId));
        await fail.Should().ThrowAsync<ConflictException>();
        db.ChangeTracker.Entries().Should().BeEmpty();
        await db.SaveChangesAsync();

        await using var observer = CreateKanbanDbContext();
        var persisted = await observer.Boards.SingleAsync();
        persisted.Version.Should().Be(board.Version);
        persisted.Name.Should().Be("Board");
        persisted.IsActive.Should().Be(operation != "reactivate");
        (await observer.Activities.SingleAsync()).Id.Should().Be(duplicateId);
    }

    [Theory]
    [InlineData("create", false)]
    [InlineData("create", true)]
    [InlineData("update", false)]
    [InlineData("update", true)]
    [InlineData("deactivate", false)]
    [InlineData("deactivate", true)]
    [InlineData("reactivate", false)]
    [InlineData("reactivate", true)]
    public async Task UncertainCommit_RetriesOrVerifiesWithoutDuplicateActivities(string operation, bool committed)
    {
        var failure = new UncertainCommit(committed);
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        var board = await SeedAsync(db, operation == "reactivate");
        failure.Enabled = true;
        await OperateAsync(db, board, operation);

        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(1);
        (await observer.Boards.CountAsync()).Should().Be(operation == "create" ? 2 : 1);
        var activity = await observer.Activities.SingleAsync();
        var persisted = await observer.Boards.SingleAsync(item => item.Id == activity.BoardId);
        if (operation == "create" || operation == "update")
            persisted.Name.Should().Be("New board");
        persisted.IsActive.Should().Be(operation != "deactivate");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreationRetry_RefreshesProjectSnapshotAndRechecksAccess(bool deactivateProject)
    {
        var failure = new UncertainCommit(false, afterRollback: async () => {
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
        var board = await SeedAsync(db);
        failure.Enabled = true;
        var create = () => OperateAsync(db, board, "create");
        if (deactivateProject)
            await create.Should().ThrowAsync<ConflictException>();
        else
            await create();

        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        if (deactivateProject) {
            (await observer.Activities.CountAsync()).Should().Be(0);
            (await observer.Boards.CountAsync()).Should().Be(1);
        } else {
            (await observer.Activities.SingleAsync()).Project!.Name.Should().Be("Renamed project");
            (await observer.Boards.CountAsync()).Should().Be(2);
        }
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    [InlineData("deactivate")]
    [InlineData("reactivate")]
    public async Task LostCommitAcknowledgement_VerifiesHistoryAfterProjectAccessIsLost(string operation)
    {
        var failure = new UncertainCommit(true, afterCommit: async () => {
            await using var competing = CreateKanbanDbContext();
            var project = await competing.Projects.SingleAsync();
            project.Deactivate();
            await competing.SaveChangesAsync();
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        var board = await SeedAsync(db, operation == "reactivate");
        failure.Enabled = true;
        await OperateAsync(db, board, operation);

        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(1);
        (await observer.Projects.SingleAsync()).IsActive.Should().BeFalse();
        (await observer.Boards.CountAsync()).Should().Be(operation == "create" ? 2 : 1);
    }

    [Fact]
    public async Task InternalCompletionAndChildChanges_DoNotCreateBoardActivities()
    {
        await using var db = CreateKanbanDbContext();
        var board = await SeedAsync(db);
        var current = await db.Boards.SingleAsync();
        db.Columns.Add(current.AddColumn("Tasks"));
        db.Statuses.Add(current.AddStatus("Done", StatusOutcome.Completed));
        current.ReevaluateFinishedState([StatusOutcome.Completed]);
        await db.SaveChangesAsync();
        current.ReevaluateFinishedState([StatusOutcome.None]);
        await db.SaveChangesAsync();
        (await db.Activities.CountAsync()).Should().Be(0);
    }

    private static ActivityRecorder Recorder(KanbanDbContext db) => new(new ActivityRepository(db), TimeProvider.System);

    private AppDbContext GetIdentityContext()
    {
        if (_identity is null) {
            _identity = CreateAppDbContext();
        }

        return _identity;
    }

    private CreateBoardHandler Creator(KanbanDbContext db, string actor = "owner", IActivityRecorder? recorder = null)
        => new(new BoardRepository(db), new ProjectRepository(db, GetIdentityContext()), new CurrentUser(actor), recorder ?? Recorder(db), new KanbanUnitOfWork(db));

    private UpdateBoardHandler Updater(KanbanDbContext db, string actor = "owner", IActivityRecorder? recorder = null)
        => new(new BoardRepository(db), new ProjectRepository(db, GetIdentityContext()), new CurrentUser(actor), recorder ?? Recorder(db), new KanbanUnitOfWork(db));

    private static UpdateBoardRequest Request(Board board) => new(board.Name, board.Description, board.StartDate, board.EndDate, board.Version);

    private async Task OperateAsync(KanbanDbContext db, Board board, string operation, string actor = "owner",
        IActivityRecorder? recorder = null, bool invalidDate = false)
    {
        var start = invalidDate ? DateTime.UtcNow.Date.AddMonths(-2) : board.StartDate;
        switch (operation) {
            case "create":
                await Creator(db, actor, recorder).HandleAsync(board.ProjectId, new("New board", null, start, null), default);
                break;
            case "update":
                await Updater(db, actor, recorder).HandleAsync(board.ProjectId, board.Id,
                    Request(board) with { Name = "New board", StartDate = start }, default);
                break;
            case "deactivate":
                await new DeactivateBoardHandler(new BoardRepository(db), new ProjectRepository(db, GetIdentityContext()), new CurrentUser(actor),
                    recorder ?? Recorder(db), new KanbanUnitOfWork(db)).HandleAsync(board.ProjectId, board.Id, board.Version, default);
                break;
            case "reactivate":
                await new ReactivateBoardHandler(new BoardRepository(db), new ProjectRepository(db, GetIdentityContext()), new CurrentUser(actor),
                    recorder ?? Recorder(db), new KanbanUnitOfWork(db)).HandleAsync(board.ProjectId, board.Id, board.Version, default);
                break;
            default:
                throw new ArgumentException(nameof(operation));
        }
    }

    private static async Task<Board> SeedAsync(KanbanDbContext db, bool inactive = false)
    {
        var project = new Project("Project", "Description", "owner");
        var board = new Board(project.Id, "Board", startDate: DateTime.UtcNow.Date);
        if (inactive)
            board.Deactivate();
        db.AddRange(project, board);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return board;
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
        private readonly Func<Task>? _afterRollback;
        private readonly Func<Task>? _afterCommit;

        public UncertainCommit(bool committed, Func<Task>? afterRollback = null, Func<Task>? afterCommit = null)
        {
            _committed = committed;
            _afterRollback = afterRollback;
            _afterCommit = afterCommit;
        }

        public bool Enabled { get; set; }
        public bool FaultInjected { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Enabled && !FaultInjected && !_committed) {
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
            if (Enabled && !FaultInjected && _committed) {
                FaultInjected = true;
                if (_afterCommit is not null)
                    await _afterCommit();
                throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
            }
        }
    }
}
