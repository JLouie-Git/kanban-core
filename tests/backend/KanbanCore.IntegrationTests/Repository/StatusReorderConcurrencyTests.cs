using System.Data.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class StatusReorderConcurrencyTests : IntegrationTestBase
{
    public StatusReorderConcurrencyTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reorder_WaitsForStatusBeforeBoard_WithoutDeadlockingConcurrentWrites(bool changeOutcome)
    {
        var (boardId, statusId, version) = await SeedBoardAsync();
        var gate = new PauseBeforeBoardLock();
        // Disable retries so a PostgreSQL deadlock cannot be hidden by a successful retry.
        await using var writer = CreateContext(gate);
        await using var reorderDb = CreateContext();
        await using var identityDb = CreateAppDbContext();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = timeout.Token;
        Task write;
        if (changeOutcome) {
            var status = await writer.Statuses.SingleAsync(status => status.Id == statusId, ct);
            status.SetOutcome(StatusOutcome.Completed);
            write = new StatusRepository(writer).SaveChangesAsync(ct);
        } else {
            var column = await writer.Columns.SingleAsync(ct);
            writer.Add(new TaskItem(boardId, column.Id, statusId, "New task", 1, DateTime.UtcNow));
            write = new TaskRepository(writer, identityDb).SaveChangesAsync(ct);
        }

        await gate.Reached.Task.WaitAsync(ct);
        await reorderDb.Database.OpenConnectionAsync(ct);
        var reorderPid = ((NpgsqlConnection)reorderDb.Database.GetDbConnection()).ProcessID;
        var repository = new StatusRepository(reorderDb);
        var moving = (await repository.GetOwnedStatusWithBoardAsync(statusId, "owner", ct))!;
        var reorder = repository.ReorderAsync(moving, 2, version, ct);
        try {
            await WaitForStatusLockAsync(reorderPid, ct);
            reorder.IsCompleted.Should().BeFalse();
        } finally {
            gate.Continue.TrySetResult();
        }
        await write;

        if (changeOutcome) {
            // The outcome write changes xmin; reorder must reject its now-stale request.
            var completeReorder = () => reorder;
            await completeReorder.Should().ThrowAsync<ConcurrencyException>();
        } else {
            await reorder;
        }

        await using var verify = CreateKanbanDbContext();
        var saved = await verify.Statuses.SingleAsync(status => status.Id == statusId, ct);
        saved.Order.Should().Be(changeOutcome ? 1 : 2);
        saved.Outcome.Should().Be(changeOutcome ? StatusOutcome.Completed : StatusOutcome.None);
        (await verify.TaskItems.CountAsync(ct)).Should().Be(changeOutcome ? 0 : 1);
        (await verify.Statuses.OrderBy(status => status.Order).Select(status => status.Order).ToListAsync(ct))
            .Should().Equal(1, 2);
    }

    [Fact]
    public async Task CreatedBeforeBoardLock_RejectsReorderWithoutChangingExistingPositions()
    {
        var (boardId, statusId, version) = await SeedBoardAsync();
        var creation = new CreateBeforeBoardLock(async () => {
            await using var competing = CreateContext();
            var board = await competing.Boards.Include(board => board.Statuses).SingleAsync(board => board.Id == boardId);
            competing.Statuses.Add(board.AddStatus("New status"));
            await new StatusRepository(competing).SaveChangesAsync(CancellationToken.None);
        });
        await using var db = CreateContext(creation);
        var repository = new StatusRepository(db);
        var moving = (await repository.GetOwnedStatusWithBoardAsync(statusId, "owner", CancellationToken.None))!;

        var reorder = () => repository.ReorderAsync(moving, 2, version, CancellationToken.None);

        await reorder.Should().ThrowAsync<ConcurrencyException>();
        creation.Created.Should().BeTrue();
        db.ChangeTracker.Entries<Status>().Should().BeEmpty();
        await using var verify = CreateKanbanDbContext();
        var statuses = await verify.Statuses.OrderBy(status => status.Order).ToListAsync();
        statuses.Select(status => status.Name).Should().Equal("Moving", "Other", "New status");
        statuses.Select(status => status.Order).Should().Equal(1, 2, 3);
    }

    private KanbanDbContext CreateContext(IInterceptor? interceptor = null)
    {
        var options = new DbContextOptionsBuilder<KanbanDbContext>().UseNpgsql(ConnectionString);
        if (interceptor is not null)
            options.AddInterceptors(interceptor);
        return new KanbanDbContext(options.Options);
    }

    private async Task<(Guid BoardId, Guid StatusId, uint Version)> SeedBoardAsync()
    {
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Reorder concurrency", "owner");
        var board = new Board(project.Id, "Board");
        board.AddColumn("Tasks");
        var moving = board.AddStatus("Moving");
        board.AddStatus("Other");
        db.AddRange(project, board);
        await db.SaveChangesAsync();
        return (board.Id, moving.Id, moving.Version);
    }

    private async Task WaitForStatusLockAsync(int processId, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(ct);
        while (true) {
            await using var command = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE pid = @pid AND wait_event_type = 'Lock' AND query LIKE '%Statuses%FOR UPDATE%')",
                connection);
            command.Parameters.AddWithValue("pid", processId);
            if ((bool)(await command.ExecuteScalarAsync(ct))!)
                return;
            await Task.Delay(25, ct);
        }
    }

    private sealed class PauseBeforeBoardLock : DbCommandInterceptor
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM \"Boards\"") && command.CommandText.Contains("FOR UPDATE")) {
                Reached.TrySetResult();
                await Continue.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    private sealed class CreateBeforeBoardLock : DbCommandInterceptor
    {
        private readonly Func<Task> _createStatus;

        public CreateBeforeBoardLock(Func<Task> createStatus)
        {
            _createStatus = createStatus;
        }

        public bool Created { get; private set; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (!Created && command.CommandText.Contains("FROM \"Boards\"") && command.CommandText.Contains("FOR UPDATE")) {
                Created = true;
                await _createStatus();
            }
            return result;
        }
    }
}
