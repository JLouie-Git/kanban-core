using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class StatusOrderUniquenessTests : IntegrationTestBase
{
    public StatusOrderUniquenessTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task Database_RejectsDuplicatePositionsWithinABoard_ButAllowsDifferentBoards()
    {
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Unique order", "owner");
        var board = new Board(project.Id, "First");
        var otherBoard = new Board(project.Id, "Second");
        board.AddStatus("Open");
        var other = board.AddStatus("Done");
        otherBoard.AddStatus("Open");
        db.AddRange(project, board, otherBoard);
        await db.SaveChangesAsync();

        other.SetOrder(1);
        var save = () => db.SaveChangesAsync();
        var failure = await save.Should().ThrowAsync<DbUpdateException>();
        failure.Which.InnerException.Should().BeOfType<PostgresException>()
            .Which.ConstraintName.Should().Be("IX_Statuses_BoardId_Order");
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 2)]
    [InlineData(0, 3)]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(1, 3)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    public async Task Reorder_HandlesBothDirectionsAndDeletionGaps(int movingIndex, int targetOrder)
    {
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Gaps", "owner");
        var board = new Board(project.Id, "Board");
        var first = board.AddStatus("First");
        var deleted = board.AddStatus("Deleted");
        var second = board.AddStatus("Second");
        var third = board.AddStatus("Third");
        db.AddRange(project, board);
        await db.SaveChangesAsync();
        db.Statuses.Remove(deleted);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var expected = new List<Guid> { first.Id, second.Id, third.Id };
        var movingId = expected[movingIndex];
        expected.RemoveAt(movingIndex);
        expected.Insert(targetOrder - 1, movingId);
        var repository = new StatusRepository(db);
        var moving = (await repository.GetOwnedStatusWithBoardAsync(movingId, "owner", CancellationToken.None))!;

        await repository.ReorderAsync(moving, targetOrder, moving.Version, CancellationToken.None);

        await using var verify = CreateKanbanDbContext();
        var statuses = await verify.Statuses.OrderBy(status => status.Order).ToListAsync();
        statuses.Select(status => status.Id).Should().Equal(expected);
        statuses.Select(status => status.Order).Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task FailedIntermediateSave_RollsBackTemporaryZeroAndDetachesRolledBackState()
    {
        Guid movingId;
        await using (var seed = CreateKanbanDbContext()) {
            var project = new Project("Project", "Rollback", "owner");
            var board = new Board(project.Id, "Board");
            board.AddStatus("First");
            movingId = board.AddStatus("Second").Id;
            seed.AddRange(project, board);
            await seed.SaveChangesAsync();
        }
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString)
            .AddInterceptors(new FailSecondSave()).Options;
        await using var db = new KanbanDbContext(options);
        var repository = new StatusRepository(db);
        var moving = (await repository.GetOwnedStatusWithBoardAsync(movingId, "owner", CancellationToken.None))!;
        var reorder = () => repository.ReorderAsync(moving, 1, moving.Version, CancellationToken.None);

        await reorder.Should().ThrowAsync<InvalidOperationException>().WithMessage("Injected save failure.");

        db.ChangeTracker.Entries<Status>().Should().BeEmpty();
        await using var verify = CreateKanbanDbContext();
        var statuses = await verify.Statuses.OrderBy(status => status.Order).ToListAsync();
        statuses.Select(status => status.Name).Should().Equal("First", "Second");
        statuses.Select(status => status.Order).Should().Equal(1, 2);
    }

    private sealed class FailSecondSave : SaveChangesInterceptor
    {
        private int _saveCount;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (++_saveCount == 2)
                throw new InvalidOperationException("Injected save failure.");
            return ValueTask.FromResult(result);
        }
    }
}
