using System.Data.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Tasks.Delete;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class TaskDeletionEligibilityTests(PostgresContainerFixture postgres) : IntegrationTestBase(postgres)
{
    [Fact]
    public async Task DeletionContext_LoadsTaskAndBothExistenceFlagsInOneQuery()
    {
        await using var seed = CreateKanbanDbContext();
        var task = await SeedAsync(seed);
        seed.Add(new TaskComment(task.Id, "owner", "Discussion"));
        seed.Add(History(task, ActivityEventType.TaskUpdated));
        await seed.SaveChangesAsync();

        var counter = new QueryCounter();
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString).AddInterceptors(counter).Options;
        await using var db = new KanbanDbContext(options);
        await using var identity = CreateAppDbContext();
        var context = await new TaskRepository(db, identity)
            .GetTaskForDeletionAsync(task.BoardId, task.Id, "owner", default);

        context.Should().NotBeNull();
        context!.Task.Id.Should().Be(task.Id);
        context.Task.Board.Project.OwnerUserId.Should().Be("owner");
        context.HasComments.Should().BeTrue();
        context.HasSignificantActivity.Should().BeTrue();
        counter.Count.Should().Be(1);
    }

    [Theory]
    [InlineData(ActivityEventType.TaskCreated, false)]
    [InlineData(ActivityEventType.TaskActivated, false)]
    [InlineData(ActivityEventType.TaskDeactivated, false)]
    [InlineData(ActivityEventType.TaskRestored, false)]
    [InlineData(ActivityEventType.TaskReordered, false)]
    [InlineData(ActivityEventType.TaskUpdated, true)]
    [InlineData(ActivityEventType.TaskDeleted, true)]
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
    public async Task Deletion_UsesEventTypeRegardlessOfPayloadAndLegacyFlag(ActivityEventType eventType, bool blocked)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db);
        var activity = History(task, eventType);
        db.Add(activity);
        await db.SaveChangesAsync();
        // Old flags can disagree with current business rules. They are never authoritative.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Activities\" SET \"IsSignificantTaskActivity\" = {!blocked} WHERE \"Id\" = {activity.Id}");

        var delete = () => Handler(db, identity).HandleAsync(task.BoardId, task.Id, task.Version, default);
        if (blocked)
            await delete.Should().ThrowAsync<ConflictException>()
                .WithMessage("Tasks with significant activity history cannot be permanently deleted.");
        else
            await delete();

        await using var verify = CreateKanbanDbContext();
        (await verify.TaskItems.AnyAsync(candidate => candidate.Id == task.Id)).Should().Be(blocked);
        (await verify.Activities.AnyAsync(candidate => candidate.Id == activity.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task UnknownStoredEvent_BlocksDeletion()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db);
        var activity = History(task, ActivityEventType.TaskCreated);
        db.Add(activity);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Activities\" SET \"EventType\" = {int.MaxValue} WHERE \"Id\" = {activity.Id}");

        var delete = () => Handler(db, identity).HandleAsync(task.BoardId, task.Id, task.Version, default);
        await delete.Should().ThrowAsync<ConflictException>().WithMessage("*significant activity history*");
        (await db.TaskItems.AnyAsync(candidate => candidate.Id == task.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task OtherTaskHistory_DoesNotBlockDeletion()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db);
        var other = new TaskItem(task.BoardId, task.ColumnId, task.StatusId, "Other task", 2, DateTime.UtcNow);
        db.Add(other);
        await db.SaveChangesAsync();
        // Historical context does not require a live navigation property.
        var snapshot = new ActivityEntitySnapshot(other.Id.ToString(), other.Title);
        db.Add(new Activity(ActivityEventType.TaskUpdated, snapshot, "owner", DateTime.UtcNow,
            new(task.Board.ProjectId.ToString(), "Project"), new(task.BoardId.ToString(), "Board"), snapshot));
        await db.SaveChangesAsync();

        await Handler(db, identity).HandleAsync(task.BoardId, task.Id, task.Version, default);
        (await db.TaskItems.SingleAsync()).Id.Should().Be(other.Id);
        other.Order.Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deletion_RechecksCurrentActiveStateAndComments(bool activate)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var task = await SeedAsync(db);
        await using (var concurrent = CreateKanbanDbContext())
        {
            if (activate)
                (await concurrent.TaskItems.SingleAsync()).SetActiveState(true);
            else
                concurrent.Add(new TaskComment(task.Id, "owner", "Discussion"));
            await concurrent.SaveChangesAsync();
        }

        // A deletion request gets a fresh context rather than the tracked seed state.
        db.ChangeTracker.Clear();
        var delete = () => Handler(db, identity).HandleAsync(task.BoardId, task.Id, task.Version, default);
        await delete.Should().ThrowAsync<ConflictException>()
            .WithMessage(activate ? "*must be inactive*" : "*comments or replies*");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SignificantEditCommittedAfterHistoryCheck_CannotBeDeleted(bool editsTaskRow)
    {
        await using var seed = CreateKanbanDbContext();
        var task = await SeedAsync(seed);
        if (!editsTaskRow)
        {
            var status = await seed.Statuses.SingleAsync();
            status.SetOutcome(StatusOutcome.Completed);
            task.ApplyStatusOutcome(status, StatusOutcome.None);
            await seed.SaveChangesAsync();
        }
        var pause = new PauseHistoryCheck();
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgresOptions => postgresOptions.EnableRetryOnFailure())
            .AddInterceptors(pause).Options;
        await using var deleting = new KanbanDbContext(options);
        await using var identity = CreateAppDbContext();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var deletion = Handler(deleting, identity).HandleAsync(task.BoardId, task.Id, task.Version, timeout.Token);
        await pause.Checked.Task.WaitAsync(timeout.Token);
        try
        {
            // Explicit test transactions use a context without automatic retries.
            var writerOptions = new DbContextOptionsBuilder<KanbanDbContext>().UseNpgsql(ConnectionString).Options;
            await using var writer = new KanbanDbContext(writerOptions);
            await using var transaction = await writer.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, timeout.Token);
            var edited = await writer.TaskItems.Include(item => item.Board).ThenInclude(board => board.Project)
                .SingleAsync(timeout.Token);
            if (editsTaskRow)
            {
                edited.UpdateDetails("Meaningful edit", null, null, edited.StatusId, edited.DueDate);
            }
            else
            {
                // Changing between terminal outcomes preserves FinishedAt and the task version.
                // The status workflow still reads the task and records significant task history.
                var status = await writer.Statuses.SingleAsync(timeout.Token);
                status.SetOutcome(StatusOutcome.Cancelled);
            }
            writer.Add(History(edited, editsTaskRow ? ActivityEventType.TaskUpdated : ActivityEventType.TaskStatusChanged));
            await writer.SaveChangesAsync(timeout.Token);
            await transaction.CommitAsync(timeout.Token);
        }
        finally
        {
            pause.Continue.TrySetResult();
        }

        var completeDelete = async () => await deletion;
        await completeDelete.Should().ThrowAsync<ConcurrencyException>();
        await using var verify = CreateKanbanDbContext();
        var persisted = await verify.TaskItems.SingleAsync();
        persisted.Title.Should().Be(editsTaskRow ? "Meaningful edit" : "Task");
        if (!editsTaskRow)
            persisted.Version.Should().Be(task.Version);
        (await verify.Activities.SingleAsync()).EventType.Should()
            .Be(editsTaskRow ? ActivityEventType.TaskUpdated : ActivityEventType.TaskStatusChanged);
    }

    [Fact]
    public async Task DeletionCommittedBeforeSignificantEdit_EditAndActivityRollBackTogether()
    {
        await using var seed = CreateKanbanDbContext();
        var task = await SeedAsync(seed);
        await using var writer = CreateKanbanDbContext();
        var edited = await writer.TaskItems.Include(item => item.Board).ThenInclude(board => board.Project).SingleAsync();
        edited.UpdateDetails("Meaningful edit", null, null, edited.StatusId, edited.DueDate);
        writer.Add(History(edited, ActivityEventType.TaskUpdated));

        await using var deleting = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        await Handler(deleting, identity).HandleAsync(task.BoardId, task.Id, task.Version, default);

        var saveEdit = () => writer.SaveChangesAsync();
        await saveEdit.Should().ThrowAsync<DbUpdateConcurrencyException>();
        await using var verify = CreateKanbanDbContext();
        (await verify.TaskItems.AnyAsync()).Should().BeFalse();
        (await verify.Activities.AnyAsync()).Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UncertainCommit_VerifiesDeletionOrRechecksEligibilityOnRetry(bool committed)
    {
        await using var seed = CreateKanbanDbContext();
        var task = await SeedAsync(seed);
        var following = new TaskItem(task.BoardId, task.ColumnId, task.StatusId, "Following task", 2, DateTime.UtcNow);
        seed.Add(following);
        await seed.SaveChangesAsync();
        var fault = new UncertainCommit(committed, async () => {
            await using var concurrent = CreateKanbanDbContext();
            concurrent.Add(History(task, ActivityEventType.TaskUpdated));
            await concurrent.SaveChangesAsync();
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgresOptions => postgresOptions.EnableRetryOnFailure())
            .AddInterceptors(fault).Options;
        await using var db = new KanbanDbContext(options);
        await using var identity = CreateAppDbContext();
        var delete = () => Handler(db, identity).HandleAsync(task.BoardId, task.Id, task.Version, default);

        if (committed)
            await delete();
        else
            await delete.Should().ThrowAsync<ConflictException>().WithMessage("*significant activity history*");

        fault.Injected.Should().BeTrue();
        await using var verify = CreateKanbanDbContext();
        (await verify.TaskItems.AnyAsync(candidate => candidate.Id == task.Id)).Should().Be(!committed);
        (await verify.TaskItems.SingleAsync(candidate => candidate.Id == following.Id)).Order.Should().Be(committed ? 1 : 2);
    }

    private static DeleteTaskHandler Handler(KanbanDbContext db, AppDbContext identity)
        => new(new CurrentUser(), new TaskRepository(db, identity), new TaskNotifier(), new KanbanUnitOfWork(db));

    private static async Task<TaskItem> SeedAsync(KanbanDbContext db)
    {
        var project = new Project("Project", "Deletion eligibility", "owner");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var status = board.AddStatus("Open");
        var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow);
        task.SetActiveState(false);
        db.AddRange(project, board, task);
        await db.SaveChangesAsync();
        return task;
    }

    private static Activity History(TaskItem task, ActivityEventType eventType)
    {
        var snapshot = new ActivityEntitySnapshot(task.Id.ToString(), task.Title);
        var entityType = ActivityEventRules.Classify(eventType).EntityType;
        var entity = entityType == ActivityEntityType.Task ? snapshot : new ActivityEntitySnapshot(Guid.NewGuid().ToString());
        return new Activity(eventType, entity, "owner", DateTime.UtcNow,
            new(task.Board.ProjectId.ToString(), "Project"), new(task.BoardId.ToString(), "Board"), snapshot);
    }

    private sealed class CurrentUser : ICurrentUser
    {
        public string UserId => "owner";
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
            => throw new NotSupportedException();
        public Task NotifyAsync(KanbanCore.Application.Features.TaskComments.TaskCommentsChanged notification, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class QueryCounter : DbCommandInterceptor
    {
        public int Count { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }
    }

    private sealed class PauseHistoryCheck : DbCommandInterceptor
    {
        public TaskCompletionSource Checked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command,
            CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("EXISTS") && command.CommandText.Contains("\"Activities\""))
            {
                Checked.TrySetResult();
                await Continue.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    private sealed class UncertainCommit(bool committed, Func<Task> afterRollback) : DbTransactionInterceptor
    {
        public bool Injected { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (!committed && !Injected)
            {
                Injected = true;
                await transaction.RollbackAsync(cancellationToken);
                await afterRollback();
                throw new NpgsqlException("Simulated lost commit acknowledgement after rollback.", new IOException());
            }
            return result;
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (committed && !Injected)
            {
                Injected = true;
                throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
            }
            return Task.CompletedTask;
        }
    }
}
