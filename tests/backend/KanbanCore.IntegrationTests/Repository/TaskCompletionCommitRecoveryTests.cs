using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Enums;
using System.Data.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Features.Columns;
using KanbanCore.Application.Features.Statuses;
using KanbanCore.Application.Features.Statuses.Delete;
using KanbanCore.Application.Features.Tasks;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class TaskCompletionCommitRecoveryTests : IntegrationTestBase
{
    public TaskCompletionCommitRecoveryTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task CompletionSave_ShouldOnlyConfirmItsOwnCommit(bool configureStatus, bool ownCommitSucceeded)
    {
        var project = new Project("Project", "Commit recovery", "owner");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var open = board.AddStatus("Open");
        var done = board.AddStatus("Done", StatusOutcome.Completed);
        var task = new TaskItem(board.Id, column.Id, open.Id, "Task", 1, DateTime.UtcNow);
        await using (var seed = CreateKanbanDbContext())
        {
            seed.AddRange(project, board, task);
            await seed.SaveChangesAsync();
        }

        var failure = new UncertainCommit(ownCommitSucceeded, async () =>
        {
            await using var competingDb = CreateKanbanDbContext();
            await using var competingIdentityDb = CreateAppDbContext();
            if (configureStatus)
            {
                var status = await competingDb.Statuses.SingleAsync(item => item.Id == open.Id);
                status.SetOutcome(StatusOutcome.Completed);
                await new StatusRepository(competingDb).SaveChangesAsync(CancellationToken.None);
            }
            else
            {
                var competingTask = await competingDb.TaskItems.SingleAsync(item => item.Id == task.Id);
                competingTask.UpdateDetails("Edited task", null, null, done.Id, competingTask.DueDate);
                await new TaskRepository(competingDb, competingIdentityDb).SaveChangesAsync(CancellationToken.None);
            }
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        await using var identityDb = CreateAppDbContext();
        Func<Task> save;
        if (configureStatus)
        {
            var status = await db.Statuses.SingleAsync(item => item.Id == open.Id);
            status.SetOutcome(StatusOutcome.Completed);
            save = () => new StatusRepository(db).SaveChangesAsync(CancellationToken.None);
        }
        else
        {
            var loaded = await db.TaskItems.SingleAsync(item => item.Id == task.Id);
            loaded.UpdateDetails("Edited task", null, null, done.Id, loaded.DueDate);
            save = () => new TaskRepository(db, identityDb).SaveChangesAsync(CancellationToken.None);
        }

        if (ownCommitSucceeded)
            await save.Should().NotThrowAsync();
        else
            await save.Should().ThrowAsync<ConcurrencyException>();
        failure.FaultInjected.Should().BeTrue();
        db.ChangeTracker.HasChanges().Should().BeFalse();
        await using var verify = CreateKanbanDbContext();
        var persisted = await verify.TaskItems.Include(item => item.Status).SingleAsync(item => item.Id == task.Id);
        persisted.Status.Outcome.Should().Be(StatusOutcome.Completed);
        persisted.FinishedAt.Should().NotBeNull();
        persisted.Title.Should().Be(configureStatus ? "Task" : "Edited task");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StatusDeletion_ShouldRecoverCommittedDeletionAndPublishOnlyOnSuccess(bool ownCommitSucceeded)
    {
        var project = new Project("Project", "Deletion recovery", "owner");
        var board = new Board(project.Id, "Board");
        var status = board.AddStatus("Unused");
        status.SetActiveState(false);
        await using (var seed = CreateKanbanDbContext())
        {
            seed.AddRange(project, board);
            await seed.SaveChangesAsync();
        }

        var failure = new UncertainCommit(ownCommitSucceeded, async () =>
        {
            await using var competingDb = CreateKanbanDbContext();
            var competingStatus = await competingDb.Statuses.SingleAsync(item => item.Id == status.Id);
            competingStatus.Rename("Changed by another writer");
            await competingDb.SaveChangesAsync();
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        var notifier = new StatusDeletionNotifier();
        var handler = new DeleteStatusHandler(new StatusRepository(db), new OwnerUser(), notifier,
            new ActivityRecorder(new ActivityRepository(db), TimeProvider.System), new KanbanUnitOfWork(db));
        Func<Task> delete = () => handler.HandleAsync(board.Id, status.Id, status.Version, CancellationToken.None);

        if (ownCommitSucceeded)
        {
            await delete.Should().NotThrowAsync();
            notifier.Notifications.Should().ContainSingle()
                .Which.Should().Be(new BoardStatusesChanged(project.Id, board.Id, BoardStatusChangeReasons.Deleted));
        }
        else
        {
            await delete.Should().ThrowAsync<ConcurrencyException>();
            notifier.Notifications.Should().BeEmpty();
        }

        failure.FaultInjected.Should().BeTrue();
        db.ChangeTracker.HasChanges().Should().BeFalse();
        await using var verify = CreateKanbanDbContext();
        (await verify.Statuses.AnyAsync(item => item.Id == status.Id)).Should().Be(!ownCommitSucceeded);
    }

    private sealed class OwnerUser : ICurrentUser
    {
        public string UserId => "owner";
    }

    private sealed class StatusDeletionNotifier : IBoardChangeNotifier
    {
        public List<BoardStatusesChanged> Notifications { get; } = [];

        public Task NotifyAsync(BoardStatusesChanged notification, CancellationToken ct = default)
        {
            Notifications.Add(notification);
            return Task.CompletedTask;
        }

        public Task NotifyAsync(BoardResourceChanged notification, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task NotifyAsync(KanbanCore.Application.Features.TaskComments.TaskCommentsChanged notification, CancellationToken ct = default) => Task.CompletedTask;

        public Task NotifyAsync(BoardColumnsChanged notification, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task NotifyAsync(BoardTasksChanged notification, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class UncertainCommit : DbTransactionInterceptor
    {
        private readonly bool _ownCommitSucceeded;
        private readonly Func<Task> _competingWrite;

        public UncertainCommit(bool ownCommitSucceeded, Func<Task> competingWrite)
        {
            _ownCommitSucceeded = ownCommitSucceeded;
            _competingWrite = competingWrite;
        }

        public bool FaultInjected { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            if (!FaultInjected && !_ownCommitSucceeded)
            {
                FaultInjected = true;
                await transaction.RollbackAsync(cancellationToken);
                await _competingWrite();
                throw new NpgsqlException("Simulated failed commit with a competing write.", new IOException());
            }
            return result;
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (!FaultInjected && _ownCommitSucceeded)
            {
                FaultInjected = true;
                throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
            }
            return Task.CompletedTask;
        }
    }
}
