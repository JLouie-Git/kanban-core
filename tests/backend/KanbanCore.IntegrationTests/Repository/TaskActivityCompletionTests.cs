using KanbanCore.Domain.Enums;
using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class TaskActivityCompletionTests : IntegrationTestBase
{
    public TaskActivityCompletionTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task UpgradeAndReactivation_ShouldReconcileMissingLegacyTimestampWithoutChangingExistingTimestamps()
    {
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Legacy inactive completion", "owner");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var completed = board.AddStatus("Completed", StatusOutcome.Completed);
        var legacyStatus = board.AddStatus("Configurable");
        var stableTask = new TaskItem(board.Id, column.Id, completed.Id, "Existing completed task", 1, DateTime.UtcNow);
        stableTask.ApplyStatusOutcome(completed, StatusOutcome.None);
        var legacyTask = new TaskItem(board.Id, column.Id, legacyStatus.Id, "Legacy inactive task", 2, DateTime.UtcNow);
        legacyTask.SetActiveState(false);
        board.ReevaluateFinishedState([StatusOutcome.Completed]);
        db.AddRange(project, board, stableTask, legacyTask);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var originalStableTask = await db.TaskItems.AsNoTracking().SingleAsync(task => task.Id == stableTask.Id);
        var originalBoard = await db.Boards.AsNoTracking().SingleAsync();
        var migrator = db.GetService<IMigrator>();
        try {
            await migrator.MigrateAsync("20261013023501_AutoBoardCompletion");
            // The old status update reconciled active tasks only, leaving this inactive task's timestamp null.
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Statuses\" SET \"IsCompleted\" = true WHERE \"Id\" = {legacyStatus.Id}");
            await migrator.MigrateAsync();

            var reactivatedTask = await db.TaskItems.Include(task => task.Status).SingleAsync(task => task.Id == legacyTask.Id);
            reactivatedTask.Status.Outcome.Should().Be(StatusOutcome.Completed);
            reactivatedTask.IsActive.Should().BeFalse();
            reactivatedTask.FinishedAt.Should().BeNull();
            var originalVersion = reactivatedTask.Version;
            var beforeReactivation = DateTime.UtcNow;

            reactivatedTask.SetActiveState(true);
            await using var identity = CreateAppDbContext();
            await new TaskRepository(db, identity).SaveChangesAsync(CancellationToken.None);
            db.ChangeTracker.Clear();

            var persistedTask = await db.TaskItems.AsNoTracking().SingleAsync(task => task.Id == legacyTask.Id);
            persistedTask.IsActive.Should().BeTrue();
            persistedTask.FinishedAt.Should().BeOnOrAfter(beforeReactivation);
            persistedTask.FinishedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
            persistedTask.Version.Should().NotBe(originalVersion);
            var preservedTask = await db.TaskItems.AsNoTracking().SingleAsync(task => task.Id == stableTask.Id);
            preservedTask.FinishedAt.Should().Be(originalStableTask.FinishedAt);
            preservedTask.Version.Should().Be(originalStableTask.Version);
            (await db.Boards.AsNoTracking().SingleAsync()).FinishedAt.Should().Be(originalBoard.FinishedAt);
        } finally {
            await migrator.MigrateAsync();
        }
    }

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
