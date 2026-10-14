using KanbanCore.Domain.Enums;
using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class TaskActivityCompletionTests(PostgresContainerFixture postgres) : IntegrationTestBase(postgres)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reactivation_ShouldReconcileCurrentStatusAndReevaluateBoard(bool statusStillCompleted)
    {
        var project = new Project("Project", "Activity completion", "owner");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var stableDone = board.AddStatus("Stable done", StatusOutcome.Completed);
        var configurableDone = board.AddStatus("Configurable done", StatusOutcome.Completed);
        var stableTask = new TaskItem(board.Id, column.Id, stableDone.Id, "Stable", 1, DateTime.UtcNow);
        var task = new TaskItem(board.Id, column.Id, configurableDone.Id, "Temporary", 2, DateTime.UtcNow);
        await using (var seed = CreateKanbanDbContext()) {
            seed.AddRange(project, board);
            await seed.SaveChangesAsync();
            seed.AddRange(stableTask, task);
            await using var identity = CreateAppDbContext();
            await new TaskRepository(seed, identity).SaveChangesAsync(CancellationToken.None);
            await seed.Entry(task).ReloadAsync();
            await seed.Entry(board).ReloadAsync();
        }

        var originalCompletion = task.FinishedAt;
        originalCompletion.Should().NotBeNull();
        var originalBoardCompletion = board.FinishedAt;
        originalBoardCompletion.Should().NotBeNull();

        await using (var db = CreateKanbanDbContext()) {
            var inactiveTask = await db.TaskItems.SingleAsync(item => item.Id == task.Id);
            inactiveTask.SetActiveState(false);
            await using var identity = CreateAppDbContext();
            await new TaskRepository(db, identity).SaveChangesAsync(CancellationToken.None);
        }

        await using (var db = CreateKanbanDbContext()) {
            var status = await db.Statuses.SingleAsync(item => item.Id == configurableDone.Id);
            status.SetOutcome(statusStillCompleted ? StatusOutcome.Completed : StatusOutcome.None);
            await new StatusRepository(db).SaveChangesAsync(CancellationToken.None);
        }

        // Outcome changes apply to inactive tasks too; editing preserves the resulting timestamp.
        await using (var db = CreateKanbanDbContext()) {
            var inactiveTask = await db.TaskItems.SingleAsync(item => item.Id == task.Id);
            inactiveTask.UpdateDetails("Edited inactive task", null, null, inactiveTask.StatusId, inactiveTask.DueDate);
            await using var identity = CreateAppDbContext();
            await new TaskRepository(db, identity).SaveChangesAsync(CancellationToken.None);
            inactiveTask.FinishedAt.Should().Be(statusStillCompleted ? originalCompletion : null);
            (await db.Boards.SingleAsync()).FinishedAt.Should().Be(originalBoardCompletion);
        }

        await using (var db = CreateKanbanDbContext()) {
            var reactivatedTask = await db.TaskItems.SingleAsync(item => item.Id == task.Id);
            reactivatedTask.SetActiveState(true);
            await using var identity = CreateAppDbContext();
            await new TaskRepository(db, identity).SaveChangesAsync(CancellationToken.None);
        }

        await using var verify = CreateKanbanDbContext();
        var persistedTask = await verify.TaskItems.Include(item => item.Status).SingleAsync(item => item.Id == task.Id);
        persistedTask.IsActive.Should().BeTrue();
        persistedTask.Status.Outcome.Should().Be(statusStillCompleted ? StatusOutcome.Completed : StatusOutcome.None);
        persistedTask.FinishedAt.Should().Be(statusStillCompleted ? originalCompletion : null);
        (await verify.Boards.SingleAsync()).FinishedAt.Should().Be(statusStillCompleted ? originalBoardCompletion : null);
    }
}
