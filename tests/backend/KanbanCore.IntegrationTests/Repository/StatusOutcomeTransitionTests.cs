using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class StatusOutcomeTransitionTests : IntegrationTestBase
{
    public StatusOutcomeTransitionTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    public static IEnumerable<object[]> Transitions =>
        from previous in Enum.GetValues<StatusOutcome>()
        from next in Enum.GetValues<StatusOutcome>()
        from changeStatusOutcome in new[] { false, true }
        select new object[] { previous, next, changeStatusOutcome };

    [Theory]
    [MemberData(nameof(Transitions))]
    public async Task Save_ShouldApplyAllTransitionsAtomically(StatusOutcome previous, StatusOutcome next, bool changeStatusOutcome)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var project = new Project("Project", "Outcomes", "owner");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var first = board.AddStatus("First", previous);
        var second = board.AddStatus("Second", next);
        var active = new TaskItem(board.Id, column.Id, first.Id, "Active", 1, DateTime.UtcNow);
        var inactive = new TaskItem(board.Id, column.Id, first.Id, "Inactive", 2, DateTime.UtcNow);
        inactive.SetActiveState(false);
        db.AddRange(project, board);
        await db.SaveChangesAsync();
        db.AddRange(active, inactive);
        var tasks = new TaskRepository(db, identity);
        await tasks.SaveChangesAsync(CancellationToken.None);
        await db.Entry(active).ReloadAsync();
        await db.Entry(inactive).ReloadAsync();
        await db.Entry(board).ReloadAsync();
        var originalTaskTime = active.FinishedAt;
        var originalInactiveTime = inactive.FinishedAt;
        var originalBoardTime = board.FinishedAt;
        var oldActiveVersion = active.Version;
        var oldInactiveVersion = inactive.Version;
        var beforeChange = DateTime.UtcNow;

        if (changeStatusOutcome) {
            first.SetOutcome(next);
            await new StatusRepository(db).SaveChangesAsync(CancellationToken.None);
        } else {
            active.Move(column.Id, second.Id, active.Order);
            inactive.Move(column.Id, second.Id, inactive.Order);
            await tasks.SaveChangesAsync(CancellationToken.None);
        }

        await using var verify = CreateKanbanDbContext();
        foreach (var task in await verify.TaskItems.Include(item => item.Status).ToListAsync()) {
            task.Status.Outcome.Should().Be(next);
            if (!next.IsTerminal())
                task.FinishedAt.Should().BeNull();
            else if (previous == next)
                task.FinishedAt.Should().Be(task.Id == active.Id ? originalTaskTime : originalInactiveTime);
            else
                task.FinishedAt.Should().BeOnOrAfter(beforeChange);
            if (previous != next && (previous.IsTerminal() || next.IsTerminal()))
                task.Version.Should().NotBe(task.Id == active.Id ? oldActiveVersion : oldInactiveVersion);
        }
        var persistedBoard = await verify.Boards.SingleAsync();
        persistedBoard.IsFinished.Should().Be(next.IsTerminal());
        if (previous.IsTerminal() && next.IsTerminal())
            persistedBoard.FinishedAt.Should().Be(originalBoardTime);
        else if (next.IsTerminal())
            persistedBoard.FinishedAt.Should().BeOnOrAfter(beforeChange);
        else
            persistedBoard.FinishedAt.Should().BeNull();
    }

    [Fact]
    public async Task StaleTerminalOutcomeChange_ShouldRollbackStatusTasksAndBoard()
    {
        await using var seed = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var project = new Project("Project", "Rollback", "owner");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var status = board.AddStatus("Terminal", StatusOutcome.Completed);
        var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow);
        seed.AddRange(project, board);
        await seed.SaveChangesAsync();
        seed.Add(task);
        await new TaskRepository(seed, identity).SaveChangesAsync(CancellationToken.None);

        await using var stale = CreateKanbanDbContext();
        var staleStatus = await stale.Statuses.SingleAsync();
        status.SetOutcome(StatusOutcome.Cancelled);
        await new StatusRepository(seed).SaveChangesAsync(CancellationToken.None);
        await using var before = CreateKanbanDbContext();
        var expectedTask = await before.TaskItems.AsNoTracking().SingleAsync();
        var expectedBoard = await before.Boards.AsNoTracking().SingleAsync();

        staleStatus.SetOutcome(StatusOutcome.Rejected);
        var save = () => new StatusRepository(stale).SaveChangesAsync(CancellationToken.None);
        await save.Should().ThrowAsync<ConcurrencyException>();
        stale.ChangeTracker.HasChanges().Should().BeFalse();
        await using var verify = CreateKanbanDbContext();
        (await verify.Statuses.SingleAsync()).Outcome.Should().Be(StatusOutcome.Cancelled);
        var persistedTask = await verify.TaskItems.SingleAsync();
        persistedTask.FinishedAt.Should().Be(expectedTask.FinishedAt);
        persistedTask.Version.Should().Be(expectedTask.Version);
        var persistedBoard = await verify.Boards.SingleAsync();
        persistedBoard.FinishedAt.Should().Be(expectedBoard.FinishedAt);
        persistedBoard.Version.Should().Be(expectedBoard.Version);
    }
}
