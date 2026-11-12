using KanbanCore.Domain.Enums;
using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class BoardCompletionMigrationTests : IntegrationTestBase
{
    public BoardCompletionMigrationTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task DatabaseUpdate_ShouldPreserveCompletionRecordedAfterTheMigration()
    {
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Existing completion history", "owner");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var done = board.AddStatus("Done", StatusOutcome.Completed);
        var task = new TaskItem(board.Id, column.Id, done.Id, "Completed task", 1, DateTime.UtcNow);
        task.ApplyStatusOutcome(done, StatusOutcome.None);
        board.ReevaluateFinishedState([StatusOutcome.Completed]);
        db.AddRange(project, board, task);
        await db.SaveChangesAsync();

        var originalBoard = await db.Boards.AsNoTracking().SingleAsync();
        var originalTask = await db.TaskItems.AsNoTracking().SingleAsync();
        originalBoard.FinishedAt.Should().NotBeNull();
        originalTask.FinishedAt.Should().NotBeNull();

        await db.GetService<IMigrator>().MigrateAsync();

        var updatedBoard = await db.Boards.AsNoTracking().SingleAsync();
        var updatedTask = await db.TaskItems.AsNoTracking().SingleAsync();
        updatedBoard.FinishedAt.Should().Be(originalBoard.FinishedAt);
        updatedTask.FinishedAt.Should().Be(originalTask.FinishedAt);
        updatedBoard.Version.Should().Be(originalBoard.Version);
        updatedTask.Version.Should().Be(originalTask.Version);
    }

    [Theory]
    [InlineData("20260727000000_AddWorkItemActiveState", false)]
    [InlineData("20261010090313_SupportTaskCompletion", true)]
    public async Task Migration_ShouldBackfillOnlyBoardsWithExplicitlyCompletedActiveTasks(string previousMigration, bool explicitlyCompleted)
    {
        Guid completedBoardId;
        await using (var seed = CreateKanbanDbContext())
        {
            var project = new Project("Project", "Migration completion", "owner");
            seed.Add(project);
            var completed = new Board(project.Id, "Completed");
            var mixed = new Board(project.Id, "Mixed");
            var inactive = new Board(project.Id, "Inactive tasks");
            var empty = new Board(project.Id, "Empty");
            seed.AddRange(completed, mixed, inactive, empty);
            foreach (var board in new[] { completed, mixed, inactive })
            {
                var column = board.AddColumn("Tasks");
                var done = board.AddStatus("Done", StatusOutcome.Completed);
                var open = board.AddStatus("Open");
                var task = new TaskItem(board.Id, column.Id, done.Id, "Done task", 1, DateTime.UtcNow);
                task.SetActiveState(board != inactive);
                var otherTask = new TaskItem(board.Id, column.Id, open.Id, "Open task", 2, DateTime.UtcNow);
                otherTask.SetActiveState(board == mixed);
                seed.AddRange(task, otherTask);
            }
            await seed.SaveChangesAsync();
            completedBoardId = completed.Id;
        }

        await using var db = CreateKanbanDbContext();
        var migrator = db.GetService<IMigrator>();
        try
        {
            await migrator.MigrateAsync(previousMigration);
            var beforeMigration = DateTime.UtcNow;
            await migrator.MigrateAsync();
            var boards = await db.Boards.AsNoTracking().ToListAsync();
            var completedBoard = boards.Single(board => board.Id == completedBoardId);
            if (explicitlyCompleted) {
                completedBoard.FinishedAt.Should().BeOnOrAfter(beforeMigration);
                completedBoard.FinishedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
            } else {
                completedBoard.FinishedAt.Should().BeNull();
            }
            boards.Where(board => board.Id != completedBoardId).Should().OnlyContain(board => board.FinishedAt == null);
            (await db.TaskItems.AsNoTracking().ToListAsync()).Should().OnlyContain(task => task.FinishedAt == null);
            var statuses = await db.Statuses.AsNoTracking().ToListAsync();
            statuses.Where(status => status.Name == "Done").Should().OnlyContain(status => status.Outcome == (explicitlyCompleted ? StatusOutcome.Completed : StatusOutcome.None));
            statuses.Where(status => status.Name == "Open").Should().OnlyContain(status => status.Outcome == StatusOutcome.None);

            // An already-applied migration must preserve its existing timestamps on update.
            await migrator.MigrateAsync();
            var updatedBoards = await db.Boards.AsNoTracking().ToListAsync();
            updatedBoards.Should().BeEquivalentTo(boards);
        }
        finally
        {
            await migrator.MigrateAsync();
        }
    }
}
