using System.Data.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class TaskCompletionCommitRecoveryTests(PostgresContainerFixture postgres) : IntegrationTestBase(postgres)
{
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
        var done = board.AddStatus("Done", true);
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
                status.SetCompletionState(true);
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
            status.SetCompletionState(true);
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
        persisted.Status.IsCompleted.Should().BeTrue();
        persisted.CompletedAt.Should().NotBeNull();
        persisted.Title.Should().Be(configureStatus ? "Task" : "Edited task");
    }

    private sealed class UncertainCommit(bool ownCommitSucceeded, Func<Task> competingWrite) : DbTransactionInterceptor
    {
        public bool FaultInjected { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            if (!FaultInjected && !ownCommitSucceeded)
            {
                FaultInjected = true;
                await transaction.RollbackAsync(cancellationToken);
                await competingWrite();
                throw new NpgsqlException("Simulated failed commit with a competing write.", new IOException());
            }
            return result;
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (!FaultInjected && ownCommitSucceeded)
            {
                FaultInjected = true;
                throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
            }
            return Task.CompletedTask;
        }
    }
}
