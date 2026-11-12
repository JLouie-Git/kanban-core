using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class StatusOutcomeMigrationTests : IntegrationTestBase
{
    public StatusOutcomeMigrationTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(StatusOutcome.Cancelled)]
    [InlineData(StatusOutcome.Rejected)]
    public async Task Downgrade_ShouldRejectUnsupportedOutcomesWithoutChangingData(StatusOutcome outcome)
    {
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Rollback protection", "owner");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var status = board.AddStatus("Terminal", outcome);
        var activeTask = new TaskItem(board.Id, column.Id, status.Id, "Active", 1, DateTime.UtcNow);
        var inactiveTask = new TaskItem(board.Id, column.Id, status.Id, "Inactive", 2, DateTime.UtcNow);
        activeTask.ApplyStatusOutcome(status, StatusOutcome.None);
        inactiveTask.ApplyStatusOutcome(status, StatusOutcome.None);
        inactiveTask.SetActiveState(false);
        board.ReevaluateFinishedState([outcome]);
        db.AddRange(project, board, activeTask, inactiveTask);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var migrator = db.GetService<IMigrator>();
        // Exercise the outcome migration independently of later schema additions.
        await migrator.MigrateAsync("20261014043238_StatusOutcomesAndFinishedAt");
        var originalStatus = await db.Statuses.AsNoTracking()
            .Select(status => new { status.Id, status.BoardId, status.Name, status.NormalizedName, status.IsActive, status.Outcome, status.Version })
            .SingleAsync();
        var originalTasks = await db.TaskItems.AsNoTracking().OrderBy(task => task.Id).ToListAsync();
        var originalBoard = await db.Boards.AsNoTracking().SingleAsync();
        var originalMigrations = await db.Database.GetAppliedMigrationsAsync();
        try {
            var rollback = () => migrator.MigrateAsync("20261013023501_AutoBoardCompletion");
            var failure = await rollback.Should().ThrowAsync<PostgresException>();
            failure.Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
            failure.Which.MessageText.Should().Contain("Cancelled or Rejected statuses exist");

            (await db.Statuses.AsNoTracking()
                .Select(status => new { status.Id, status.BoardId, status.Name, status.NormalizedName, status.IsActive, status.Outcome, status.Version })
                .SingleAsync()).Should().BeEquivalentTo(originalStatus);
            (await db.TaskItems.AsNoTracking().OrderBy(task => task.Id).ToListAsync()).Should().BeEquivalentTo(originalTasks);
            (await db.Boards.AsNoTracking().SingleAsync()).Should().BeEquivalentTo(originalBoard);
            (await db.Database.GetAppliedMigrationsAsync()).Should().Equal(originalMigrations);

            // Resolve unsupported outcomes through the normal workflow before an intentional rollback.
            await migrator.MigrateAsync();
            var statusForUpdate = await db.Statuses.SingleAsync();
            statusForUpdate.SetOutcome(StatusOutcome.None);
            await new StatusRepository(db).SaveChangesAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            await migrator.MigrateAsync("20261013023501_AutoBoardCompletion");
            await migrator.MigrateAsync();
            (await db.Statuses.AsNoTracking().SingleAsync()).Outcome.Should().Be(StatusOutcome.None);
            (await db.TaskItems.AsNoTracking().ToListAsync()).Should().OnlyContain(task => task.FinishedAt == null);
            (await db.Boards.AsNoTracking().SingleAsync()).FinishedAt.Should().BeNull();
        } finally {
            await migrator.MigrateAsync();
        }
    }

    [Theory]
    [InlineData(StatusOutcome.Cancelled)]
    [InlineData(StatusOutcome.Rejected)]
    public async Task Downgrade_ShouldRejectUnsupportedInactiveStatusesEvenWithoutTasks(StatusOutcome outcome)
    {
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Unused status rollback protection", "owner");
        var board = new Board(project.Id, "Board");
        var status = board.AddStatus("Unused terminal", outcome);
        status.SetActiveState(false);
        db.AddRange(project, board);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var migrator = db.GetService<IMigrator>();
        try {
            await migrator.MigrateAsync("20261014043238_StatusOutcomesAndFinishedAt");
            var rollback = () => migrator.MigrateAsync("20261013023501_AutoBoardCompletion");
            var failure = await rollback.Should().ThrowAsync<PostgresException>();
            failure.Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
            var persistedStatus = await db.Statuses.AsNoTracking()
                .Select(status => new { status.Outcome, status.IsActive }).SingleAsync();
            persistedStatus.Outcome.Should().Be(outcome);
            persistedStatus.IsActive.Should().BeFalse();
        } finally {
            await migrator.MigrateAsync();
        }
    }

    [Fact]
    public async Task Upgrade_ShouldMapExplicitFlagsAndPreserveTaskAndBoardTimestamps()
    {
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Migration", "owner");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        // Names intentionally contradict the configured outcomes.
        var completed = board.AddStatus("Cancelled", StatusOutcome.Completed);
        var nonterminal = board.AddStatus("Done", StatusOutcome.None);
        var task = new TaskItem(board.Id, column.Id, completed.Id, "Finished", 1, DateTime.UtcNow);
        task.ApplyStatusOutcome(completed, StatusOutcome.None);
        var openTask = new TaskItem(board.Id, column.Id, nonterminal.Id, "Open", 2, DateTime.UtcNow);
        openTask.SetActiveState(false);
        board.ReevaluateFinishedState([StatusOutcome.Completed]);
        db.AddRange(project, board, task, openTask);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var oldTask = await db.TaskItems.AsNoTracking().SingleAsync(item => item.Id == task.Id);
        var oldBoard = await db.Boards.AsNoTracking().SingleAsync();
        var migrator = db.GetService<IMigrator>();
        try {
            await migrator.MigrateAsync("20261013023501_AutoBoardCompletion");
            await using (var connection = new NpgsqlConnection(ConnectionString)) {
                await connection.OpenAsync();
                await using var command = new NpgsqlCommand("""
                    SELECT "IsCompleted" FROM "Statuses" WHERE "Id" = @id
                    """, connection);
                command.Parameters.AddWithValue("id", completed.Id);
                ((bool)(await command.ExecuteScalarAsync())!).Should().BeTrue();
            }
            await migrator.MigrateAsync();
            var statuses = await db.Statuses.AsNoTracking().ToListAsync();
            statuses.Single(item => item.Id == completed.Id).Outcome.Should().Be(StatusOutcome.Completed);
            statuses.Single(item => item.Id == nonterminal.Id).Outcome.Should().Be(StatusOutcome.None);
            var updatedTask = await db.TaskItems.AsNoTracking().SingleAsync(item => item.Id == task.Id);
            var updatedBoard = await db.Boards.AsNoTracking().SingleAsync();
            updatedTask.FinishedAt.Should().Be(oldTask.FinishedAt);
            updatedBoard.FinishedAt.Should().Be(oldBoard.FinishedAt);
            updatedTask.Version.Should().Be(oldTask.Version);
            updatedBoard.Version.Should().Be(oldBoard.Version);
            (await db.TaskItems.AsNoTracking().SingleAsync(item => item.Id == openTask.Id)).FinishedAt.Should().BeNull();
            var invalidOutcome = () => db.Database.ExecuteSqlRawAsync("UPDATE \"Statuses\" SET \"Outcome\" = 99");
            var failure = await invalidOutcome.Should().ThrowAsync<PostgresException>();
            failure.Which.ConstraintName.Should().Be("CK_Statuses_Outcome");
        } finally {
            await migrator.MigrateAsync();
        }
    }
}
