using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class StatusOutcomeMigrationTests(PostgresContainerFixture postgres) : IntegrationTestBase(postgres)
{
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
