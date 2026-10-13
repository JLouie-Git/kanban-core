using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class BoardCompletionMigrationTests(PostgresContainerFixture postgres) : IntegrationTestBase(postgres)
{
    [Theory]
    [InlineData("20260727000000_AddWorkItemActiveState", false)]
    [InlineData("20261010090313_SupportTaskCompletion", true)]
    public async Task Migration_ShouldPreserveCompletionDefaultsWithoutBackfilling(string previousMigration, bool explicitlyCompleted)
    {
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
                var done = board.AddStatus("Done", true);
                var open = board.AddStatus("Open");
                var task = new TaskItem(board.Id, column.Id, done.Id, "Done task", 1, DateTime.UtcNow);
                task.SetActiveState(board != inactive);
                var otherTask = new TaskItem(board.Id, column.Id, open.Id, "Open task", 2, DateTime.UtcNow);
                otherTask.SetActiveState(board == mixed);
                seed.AddRange(task, otherTask);
            }
            await seed.SaveChangesAsync();
        }

        await using var db = CreateKanbanDbContext();
        var migrator = db.GetService<IMigrator>();
        try
        {
            await migrator.MigrateAsync(previousMigration);
            await migrator.MigrateAsync();
            var boards = await db.Boards.AsNoTracking().ToListAsync();
            boards.Should().OnlyContain(board => board.CompletedAt == null);
            (await db.TaskItems.AsNoTracking().ToListAsync()).Should().OnlyContain(task => task.CompletedAt == null);
            var statuses = await db.Statuses.AsNoTracking().ToListAsync();
            statuses.Where(status => status.Name == "Done").Should().OnlyContain(status => status.IsCompleted == explicitlyCompleted);
            statuses.Where(status => status.Name == "Open").Should().OnlyContain(status => !status.IsCompleted);
        }
        finally
        {
            await migrator.MigrateAsync();
        }
    }
}
