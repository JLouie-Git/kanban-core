using KanbanCore.Application.Features.Activities.Common;
using System.Data.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Features.Columns;
using KanbanCore.Application.Features.Statuses;
using KanbanCore.Application.Features.Statuses.Reorder;
using KanbanCore.Application.Features.Tasks;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class StatusReorderRecoveryTests : IntegrationTestBase
{
    public StatusReorderRecoveryTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task DeletedBeforeLock_RejectsReorderWithoutChangingOtherPositionsOrPublishing()
    {
        var (boardId, movingId, version) = await SeedBoardAsync();
        var deletion = new DeleteBeforeLock(async () => {
            await using var competing = CreateKanbanDbContext();
            await competing.Statuses.Where(status => status.Id == movingId).ExecuteDeleteAsync();
        });
        await using var db = CreateInterceptedContext(deletion);
        var notifier = new StatusNotifier();
        var handler = new ReorderStatusHandler(new StatusRepository(db), new OwnerUser(), notifier,
            new ActivityRecorder(new ActivityRepository(db), TimeProvider.System), new KanbanUnitOfWork(db));

        var reorder = () => handler.HandleAsync(boardId, movingId, new ReorderStatusRequest(2, version), CancellationToken.None);

        await reorder.Should().ThrowAsync<ConcurrencyException>();
        deletion.FaultInjected.Should().BeTrue();
        notifier.Notifications.Should().BeEmpty();
        db.ChangeTracker.Entries<Status>().Should().BeEmpty();
        await using var verify = CreateKanbanDbContext();
        var remaining = await verify.Statuses.SingleAsync();
        remaining.Name.Should().Be("Other");
        remaining.Order.Should().Be(2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UncertainCommit_ConfirmsOnlyItsOwnReorder_AndPublishesOnceOnSuccess(bool ownCommitSucceeded)
    {
        var (boardId, movingId, version) = await SeedBoardAsync();
        var failure = new UncertainCommit(ownCommitSucceeded, async () => {
            // A competing writer saves the same requested order with a different transaction version.
            await using var competing = CreateKanbanDbContext();
            var repository = new StatusRepository(competing);
            var moving = (await repository.GetOwnedStatusWithBoardAsync(movingId, "owner", CancellationToken.None))!;
            await repository.ReorderAsync(moving, 2, moving.Version, CancellationToken.None);
        });
        await using var db = CreateInterceptedContext(failure);
        var notifier = new StatusNotifier();
        var handler = new ReorderStatusHandler(new StatusRepository(db), new OwnerUser(), notifier,
            new ActivityRecorder(new ActivityRepository(db), TimeProvider.System), new KanbanUnitOfWork(db));
        var reorder = () => handler.HandleAsync(boardId, movingId, new ReorderStatusRequest(2, version), CancellationToken.None);

        if (ownCommitSucceeded) {
            await reorder.Should().NotThrowAsync();
            var notification = notifier.Notifications.Should().ContainSingle().Subject;
            notification.BoardId.Should().Be(boardId);
            notification.Reason.Should().Be(BoardStatusChangeReasons.Reordered);
        } else {
            await reorder.Should().ThrowAsync<ConcurrencyException>();
            notifier.Notifications.Should().BeEmpty();
            db.ChangeTracker.Entries<Status>().Should().BeEmpty();
        }

        failure.FaultInjected.Should().BeTrue();
        db.ChangeTracker.HasChanges().Should().BeFalse();
        await using var verify = CreateKanbanDbContext();
        var statuses = await verify.Statuses.OrderBy(status => status.Order).ToListAsync();
        statuses.Select(status => status.Name).Should().Equal("Other", "Moving");
        statuses.Select(status => status.Order).Should().Equal(1, 2);
        statuses.Single(status => status.Id == movingId).Version.Should().NotBe(version);
    }

    private async Task<(Guid BoardId, Guid MovingId, uint Version)> SeedBoardAsync()
    {
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Reorder recovery", "owner");
        var board = new Board(project.Id, "Board");
        var moving = board.AddStatus("Moving");
        moving.SetActiveState(false);
        board.AddStatus("Other");
        db.AddRange(project, board);
        await db.SaveChangesAsync();
        return (board.Id, moving.Id, moving.Version);
    }

    private KanbanDbContext CreateInterceptedContext(IInterceptor interceptor)
    {
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure(2, TimeSpan.Zero, null))
            .AddInterceptors(interceptor).Options;
        return new KanbanDbContext(options);
    }

    private sealed class OwnerUser : ICurrentUser
    {
        public string UserId => "owner";
    }

    private sealed class StatusNotifier : IBoardChangeNotifier
    {
        public List<BoardStatusesChanged> Notifications { get; } = [];

        public Task NotifyAsync(BoardStatusesChanged notification, CancellationToken ct = default)
        {
            Notifications.Add(notification);
            return Task.CompletedTask;
        }

        public Task NotifyAsync(BoardResourceChanged notification, CancellationToken ct = default) => throw new NotSupportedException();
        public Task NotifyAsync(KanbanCore.Application.Features.TaskComments.TaskCommentsChanged notification, CancellationToken ct = default) => Task.CompletedTask;

        public Task NotifyAsync(BoardColumnsChanged notification, CancellationToken ct = default) => throw new NotSupportedException();
        public Task NotifyAsync(BoardTasksChanged notification, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class DeleteBeforeLock : DbCommandInterceptor
    {
        private readonly Func<Task> _deleteStatus;

        public DeleteBeforeLock(Func<Task> deleteStatus)
        {
            _deleteStatus = deleteStatus;
        }

        public bool FaultInjected { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            // Delete after the authorization read but before reorder acquires its status locks.
            if (!FaultInjected && command.CommandText.Contains("FROM \"Statuses\"") &&
                command.CommandText.Contains("FOR UPDATE"))
            {
                FaultInjected = true;
                await _deleteStatus();
            }
            return result;
        }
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
            if (!FaultInjected && !_ownCommitSucceeded) {
                FaultInjected = true;
                await transaction.RollbackAsync(cancellationToken);
                await _competingWrite();
                throw new NpgsqlException("Simulated failed commit with a competing reorder.", new IOException());
            }
            return result;
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (!FaultInjected && _ownCommitSucceeded) {
                FaultInjected = true;
                throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
            }
            return Task.CompletedTask;
        }
    }
}
