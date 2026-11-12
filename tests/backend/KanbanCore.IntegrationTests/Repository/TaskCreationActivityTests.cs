using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using KanbanCore.Application.Features.Tasks;
using KanbanCore.Infrastructure.Services;
using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;
using Npgsql;
using System.Data.Common;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class TaskCreationActivityTests : IntegrationTestBase
{
    public TaskCreationActivityTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(StatusOutcome.None)]
    [InlineData(StatusOutcome.Completed)]
    public async Task Create_RecordsOneHistoricalEventWithoutInitialFieldUpdates(StatusOutcome outcome)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var board = await SeedAsync(db, outcome);
        var notifier = new TaskNotifier();
        var handler = CreateHandler(db, identity, notifier);
        var before = DateTime.UtcNow;

        var response = await handler.HandleAsync(board.Id, Request(board), CancellationToken.None);
        var after = DateTime.UtcNow;
        await db.SaveChangesAsync(); // Another save must not duplicate history.

        await using (var observer = CreateKanbanDbContext())
        {
            var activity = await observer.Activities.AsNoTracking().SingleAsync();
            activity.EventType.Should().Be(ActivityEventType.TaskCreated);
            activity.ActorUserId.Should().Be("owner");
            activity.OccurredAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(after);
            activity.OccurredAt.Kind.Should().Be(DateTimeKind.Utc);
            activity.EntityId.Should().Be(response.Id.ToString());
            activity.TaskId.Should().Be(response.Id);
            activity.Entity.Name.Should().Be("Original title");
            activity.Task!.Name.Should().Be("Original title");
            activity.ProjectId.Should().Be(board.ProjectId);
            activity.Project!.Name.Should().Be("Project");
            activity.BoardId.Should().Be(board.Id);
            activity.Board!.Name.Should().Be("Board");
            activity.FieldChanges.Should().BeEmpty();
            activity.IsSignificantTaskActivity.Should().BeFalse();
            var task = await observer.TaskItems.SingleAsync(item => item.Id == response.Id);
            task.Description.Should().Be("Initial description");
            task.Order.Should().Be(1);
            task.StatusId.Should().Be(board.Statuses.Single().Id);
            task.FinishedAt.HasValue.Should().Be(outcome == StatusOutcome.Completed);
            (await observer.TaskItems.OrderBy(item => item.Order).Select(item => item.Order).ToListAsync())
                .Should().Equal(1, 2);
        }

        var createdTask = await db.TaskItems.SingleAsync(item => item.Id == response.Id);
        createdTask.UpdateDetails("Renamed task", createdTask.Description, null, createdTask.StatusId, createdTask.DueDate);
        await new TaskRepository(db, identity).SaveChangesAsync(CancellationToken.None);
        await using var verification = CreateKanbanDbContext();
        (await verification.Activities.AsNoTracking().SingleAsync()).Task!.Name.Should().Be("Original title");
        notifier.Notifications.Should().ContainSingle().Which.TaskId.Should().Be(response.Id);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("invalid")]
    [InlineData("unauthorized")]
    public async Task RejectedCreation_DoesNotRecordHistory(string rejection)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var board = await SeedAsync(db);
        var request = Request(board);
        if (rejection == "duplicate") request = request with { Title = " existing " };
        if (rejection == "invalid") request = request with { Title = " " };
        var notifier = new TaskNotifier();
        var handler = CreateHandler(db, identity, notifier, rejection == "unauthorized" ? "outsider" : "owner");

        var create = () => handler.HandleAsync(board.Id, request, CancellationToken.None);
        if (rejection == "duplicate") await create.Should().ThrowAsync<ConflictException>();
        if (rejection == "invalid") await create.Should().ThrowAsync<ArgumentException>();
        if (rejection == "unauthorized") await create.Should().ThrowAsync<NotFoundException>();

        await using var observer = CreateKanbanDbContext();
        notifier.Notifications.Should().BeEmpty();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.TaskItems.SingleAsync()).Title.Should().Be("Existing");
    }

    [Fact]
    public async Task ActivityInsertFailure_RollsBackTaskAndShiftedOrders()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var board = await SeedAsync(db);
        var recorder = new ActivityRecorder(new ActivityRepository(db), TimeProvider.System);
        var existingActivityId = Guid.NewGuid();
        recorder.Record(new(ActivityEventType.UserAccountCreated, new("account"), null, ActivityId: existingActivityId));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var failingRecorder = new DuplicateActivityRecorder(recorder, existingActivityId);
        var notifier = new TaskNotifier();
        var handler = new CreateTaskHandler(new CurrentUser("owner"),
            new UserService(db, identity, Options.Create(new ProjectOptions()), new CurrentUser("admin")), new TaskRepository(db, identity), notifier,
            failingRecorder, new KanbanUnitOfWork(db));

        var create = () => handler.HandleAsync(board.Id, Request(board), CancellationToken.None);
        var failure = await create.Should().ThrowAsync<DbUpdateException>();
        failure.Which.InnerException.Should().BeOfType<PostgresException>()
            .Which.ConstraintName.Should().Be("PK_Activities");
        notifier.Notifications.Should().BeEmpty();
        db.ChangeTracker.Entries().Should().BeEmpty();

        await using var observer = CreateKanbanDbContext();
        var task = await observer.TaskItems.SingleAsync();
        task.Title.Should().Be("Existing");
        task.Order.Should().Be(1);
        (await observer.Activities.SingleAsync()).Id.Should().Be(existingActivityId);
    }

    [Fact]
    public async Task TransientFailureAfterSave_RetriesWithExactlyOneActivity()
    {
        var failure = new FailOnceAfterTaskSave();
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        await using var identity = CreateAppDbContext();
        var board = await SeedAsync(db);
        var handler = CreateHandler(db, identity, new TaskNotifier());

        var response = await handler.HandleAsync(board.Id, Request(board), CancellationToken.None);

        failure.Attempts.Should().Be(2);
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.SingleAsync()).TaskId.Should().Be(response.Id);
        (await observer.TaskItems.CountAsync()).Should().Be(2);
        (await observer.TaskItems.OrderBy(item => item.Order).Select(item => item.Order).ToListAsync())
            .Should().Equal(1, 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UncertainCommit_PersistsExactlyOneTaskActivity(bool commitSucceeded)
    {
        var failure = new UncertainCommit(commitSucceeded);
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        await using var identity = CreateAppDbContext();
        var board = await SeedAsync(db);
        failure.Enabled = true;
        var notifier = new TaskNotifier();

        var response = await CreateHandler(db, identity, notifier)
            .HandleAsync(board.Id, Request(board), CancellationToken.None);

        failure.FaultInjected.Should().BeTrue();
        notifier.Notifications.Should().ContainSingle();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.SingleAsync()).TaskId.Should().Be(response.Id);
        (await observer.TaskItems.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task TaskInsertConstraintFailure_RollsBackHistoryAndShiftedOrders()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var board = await SeedAsync(db);
        var duplicate = new TaskItem(board.Id, board.Columns.Single().Id, board.Statuses.Single().Id,
            "Existing", 1, DateTime.UtcNow.AddDays(1));
        var snapshot = new ActivityEntitySnapshot(duplicate.Id.ToString(), duplicate.Title);
        var recorder = new ActivityRecorder(new ActivityRepository(db), TimeProvider.System);

        // Simulate a duplicate that wins after handler validation, leaving the database to reject this insert.
        var unitOfWork = new KanbanUnitOfWork(db);
        var repository = new TaskRepository(db, identity);
        var create = () => unitOfWork.ExecuteAsync(operation: async ct =>
        {
            recorder.Record(new(ActivityEventType.TaskCreated, snapshot, "owner",
                new(board.ProjectId.ToString(), "Project"), new(board.Id.ToString(), board.Name), snapshot));
            return await repository.AddAtOrderAsync(duplicate, ct);
        }, verifySucceeded: ct => db.TaskItems.AsNoTracking().AnyAsync(item => item.Id == duplicate.Id, ct));
        await create.Should().ThrowAsync<ConflictException>().WithMessage("Task title already exists.");

        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        var task = await observer.TaskItems.SingleAsync();
        task.Title.Should().Be("Existing");
        task.Order.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkflowFailureAfterSave_RollsBackTaskAndHistoryAndClearsAbandonedChanges(bool cancelled)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var board = await SeedAsync(db);
        var task = new TaskItem(board.Id, board.Columns.Single().Id, board.Statuses.Single().Id,
            "Must roll back", 1, DateTime.UtcNow.AddDays(1));
        var snapshot = new ActivityEntitySnapshot(task.Id.ToString(), task.Title);
        var repository = new TaskRepository(db, identity);
        var unitOfWork = new KanbanUnitOfWork(db);
        var recorder = new ActivityRecorder(new ActivityRepository(db), TimeProvider.System);
        using var cancellation = new CancellationTokenSource();

        // A later workflow failure must also roll back writes already saved by the repository.
        async Task<Status> CreateThenFailAsync(CancellationToken ct)
        {
            await repository.AddAtOrderAsync(task, ct);
            recorder.Record(new(ActivityEventType.TaskCreated, snapshot, "owner",
                new(board.ProjectId.ToString(), "Project"), new(board.Id.ToString(), board.Name), snapshot));
            await unitOfWork.SaveChangesAsync(ct);

            await using var observer = CreateKanbanDbContext();
            (await observer.TaskItems.CountAsync()).Should().Be(1);
            (await observer.Activities.CountAsync()).Should().Be(0);

            if (cancelled)
            {
                cancellation.Cancel();
                ct.ThrowIfCancellationRequested();
            }

            throw new InvalidOperationException("Simulated business failure after saving.");
        }

        var create = () => unitOfWork.ExecuteAsync(operation: CreateThenFailAsync,
            verifySucceeded: ct => db.TaskItems.AsNoTracking().AnyAsync(item => item.Id == task.Id, ct), ct: cancellation.Token);
        if (cancelled)
            await create.Should().ThrowAsync<OperationCanceledException>();
        else
            await create.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Simulated business failure after saving.");

        db.ChangeTracker.Entries().Should().BeEmpty();
        await db.SaveChangesAsync(); // Reusing this scope cannot accidentally save the abandoned activity.
        await using var verification = CreateKanbanDbContext();
        (await verification.Activities.CountAsync()).Should().Be(0);
        var existing = await verification.TaskItems.SingleAsync();
        existing.Title.Should().Be("Existing");
        existing.Order.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retry_RefreshesHistoricalContextAndRechecksActiveBoard(bool deactivateBoard)
    {
        var boardId = Guid.Empty;
        var failure = new UncertainCommit(commitSucceeded: false, afterRollback: async () =>
        {
            await using var competing = CreateKanbanDbContext();
            var board = await competing.Boards.Include(item => item.Project).SingleAsync(item => item.Id == boardId);
            board.Project.UpdateInfo("Renamed project", board.Project.Description, null, null);
            board.UpdateInfo("Renamed board", board.Description, null, null);
            if (deactivateBoard)
                board.Deactivate();
            await competing.SaveChangesAsync();
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        await using var identity = CreateAppDbContext();
        var seededBoard = await SeedAsync(db);
        boardId = seededBoard.Id;
        failure.Enabled = true;
        var notifier = new TaskNotifier();
        var create = () => CreateHandler(db, identity, notifier)
            .HandleAsync(boardId, Request(seededBoard), CancellationToken.None);

        if (deactivateBoard)
        {
            await create.Should().ThrowAsync<ConflictException>().WithMessage("Board is inactive.");
            notifier.Notifications.Should().BeEmpty();
            await using var observer = CreateKanbanDbContext();
            (await observer.Activities.CountAsync()).Should().Be(0);
            (await observer.TaskItems.CountAsync()).Should().Be(1);
        }
        else
        {
            var response = await create();
            notifier.Notifications.Should().ContainSingle();
            await using var observer = CreateKanbanDbContext();
            var activity = await observer.Activities.SingleAsync();
            activity.Project!.Name.Should().Be("Renamed project");
            activity.Board!.Name.Should().Be("Renamed board");
            activity.TaskId.Should().Be(response.Id);
        }
        failure.FaultInjected.Should().BeTrue();
    }

    [Fact]
    public async Task LostCommitAcknowledgement_AfterTaskDeletion_VerifiesHistoryWithoutRecreatingTask()
    {
        Guid? committedActivityId = null;
        var failure = new UncertainCommit(commitSucceeded: true, afterCommit: async () =>
        {
            await using var competing = CreateKanbanDbContext();
            var activity = await competing.Activities.SingleAsync();
            committedActivityId = activity.Id;
            await competing.TaskItems.Where(item => item.Id == activity.TaskId).ExecuteDeleteAsync();
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        await using var identity = CreateAppDbContext();
        var board = await SeedAsync(db);
        failure.Enabled = true;
        var notifier = new TaskNotifier();

        var response = await CreateHandler(db, identity, notifier)
            .HandleAsync(board.Id, Request(board), CancellationToken.None);

        failure.FaultInjected.Should().BeTrue();
        notifier.Notifications.Should().ContainSingle();
        await using var observer = CreateKanbanDbContext();
        var persisted = await observer.Activities.SingleAsync();
        committedActivityId.Should().Be(persisted.Id);
        persisted.TaskId.Should().Be(response.Id);
        (await observer.TaskItems.CountAsync()).Should().Be(1);
        (await observer.TaskItems.AnyAsync(item => item.Id == response.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task AddAtOrder_RejectsUnownedTransactionBeforeWriting_AndLeavesItToCaller()
    {
        await using var seed = CreateKanbanDbContext();
        var board = await SeedAsync(seed);
        var options = new DbContextOptionsBuilder<KanbanDbContext>().UseNpgsql(ConnectionString).Options;
        await using var db = new KanbanDbContext(options);
        await using var identity = CreateAppDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var task = new TaskItem(board.Id, board.Columns.Single().Id, board.Statuses.Single().Id,
            "Must not save", 1, DateTime.UtcNow.AddDays(1));

        var create = () => new TaskRepository(db, identity).AddAtOrderAsync(task, CancellationToken.None);
        await create.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Task creation can only join a transaction owned by the Kanban unit of work.");

        db.Database.CurrentTransaction.Should().BeSameAs(transaction);
        db.ChangeTracker.Entries().Should().BeEmpty();
        db.Projects.Add(new Project("Caller can still commit", "Description", "owner"));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Projects.CountAsync()).Should().Be(2);
        (await observer.TaskItems.CountAsync()).Should().Be(1);
    }

    private static CreateTaskHandler CreateHandler(KanbanDbContext db, AppDbContext identity,
        IBoardChangeNotifier notifier, string actor = "owner")
        => new(new CurrentUser(actor), new UserService(db, identity, Options.Create(new ProjectOptions()), new CurrentUser("admin")),
            new TaskRepository(db, identity), notifier,
            new ActivityRecorder(new ActivityRepository(db), TimeProvider.System), new KanbanUnitOfWork(db));

    private static CreateTaskRequest Request(Board board)
        => new(board.Columns.Single().Id, " Original title ", " Initial description ", null, 1,
            board.Statuses.Single().Id, DateTime.UtcNow.AddDays(1));

    private static async Task<Board> SeedAsync(KanbanDbContext db, StatusOutcome outcome = StatusOutcome.None)
    {
        var project = new Project("Project", "Description", "owner");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var status = board.AddStatus("Status", outcome);
        db.AddRange(project, board, new TaskItem(board.Id, column.Id, status.Id, "Existing", 1, DateTime.UtcNow.AddDays(1)));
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

    private sealed class DuplicateActivityRecorder
        : IActivityRecorder
    {
        private readonly IActivityRecorder _recorder;
        private readonly Guid _duplicateId;

        public DuplicateActivityRecorder(IActivityRecorder recorder, Guid duplicateId)
        {
            _recorder = recorder;
            _duplicateId = duplicateId;
        }

        public void Record(RecordActivityRequest request)
        {
            _recorder.Record(request with { ActivityId = _duplicateId });
        }

        public Task<bool> IsRecordedAsync(Guid activityId, CancellationToken ct)
            => _recorder.IsRecordedAsync(activityId, ct);
    }

    private sealed class TaskNotifier : IBoardChangeNotifier
    {
        public List<BoardTasksChanged> Notifications { get; } = [];

        public Task NotifyAsync(BoardTasksChanged notification, CancellationToken ct = default)
        {
            Notifications.Add(notification);
            return Task.CompletedTask;
        }

        public Task NotifyAsync(KanbanCore.Application.Features.Boards.BoardResourceChanged notification, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task NotifyAsync(KanbanCore.Application.Features.Columns.BoardColumnsChanged notification, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task NotifyAsync(KanbanCore.Application.Features.Statuses.BoardStatusesChanged notification, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task NotifyAsync(KanbanCore.Application.Features.TaskComments.TaskCommentsChanged notification, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class UncertainCommit : DbTransactionInterceptor
    {
        private readonly bool _commitSucceeded;
        private readonly Func<Task>? _afterRollback;
        private readonly Func<Task>? _afterCommit;

        public UncertainCommit(
            bool commitSucceeded,
            Func<Task>? afterRollback = null,
            Func<Task>? afterCommit = null)
        {
            _commitSucceeded = commitSucceeded;
            _afterRollback = afterRollback;
            _afterCommit = afterCommit;
        }

        public bool Enabled { get; set; }
        public bool FaultInjected { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Enabled && !FaultInjected && !_commitSucceeded)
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
            if (Enabled && !FaultInjected && _commitSucceeded)
            {
                FaultInjected = true;
                if (_afterCommit is not null)
                    await _afterCommit();
                throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
            }
        }
    }

    private sealed class FailOnceAfterTaskSave : SaveChangesInterceptor
    {
        public int Attempts { get; private set; }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<Activity>().Any())
            {
                Attempts++;
                if (Attempts == 1)
                    throw new NpgsqlException("Simulated transient connection failure after saving.", new IOException());
            }
            return ValueTask.FromResult(result);
        }
    }
}
