using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class StatusOrderingMigrationTests : IntegrationTestBase
{
    public StatusOrderingMigrationTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task UniqueOrderUpgrade_RepairsDuplicatesBeforeEnforcingUniqueness()
    {
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Duplicate order migration", "owner");
        var board = new Board(project.Id, "Board");
        board.AddStatus("Zebra");
        board.AddStatus("Alpha").SetActiveState(false);
        db.AddRange(project, board);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var migrator = db.GetService<IMigrator>();
        try {
            await migrator.MigrateAsync("20261015081333_StatusOrdering");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Statuses\" SET \"Order\" = 3 WHERE \"BoardId\" = {board.Id}");
            await migrator.MigrateAsync();
            var statuses = await db.Statuses.AsNoTracking().OrderBy(status => status.Order).ToListAsync();
            statuses.Select(status => status.Name).Should().Equal("Alpha", "Zebra");
            statuses.Select(status => status.Order).Should().Equal(1, 2);
            statuses[0].IsActive.Should().BeFalse();
        } finally {
            await migrator.MigrateAsync();
        }
    }

    [Fact]
    public async Task Upgrade_PreservesAlphabeticalOrder_PerBoard_IncludingInactiveStatuses()
    {
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Status ordering", "owner");
        var first = new Board(project.Id, "First");
        var second = new Board(project.Id, "Second");
        first.AddStatus("Zebra");
        first.AddStatus("Alpha").SetActiveState(false);
        second.AddStatus("Only");
        db.AddRange(project, first, second);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var migrator = db.GetService<IMigrator>();
        try {
            await migrator.MigrateAsync("20261014043238_StatusOutcomesAndFinishedAt");
            await migrator.MigrateAsync();
            var statuses = await db.Statuses.AsNoTracking().Where(status => status.BoardId == first.Id)
                .OrderBy(status => status.Order).ToListAsync();
            statuses.Select(status => status.Name).Should().Equal("Alpha", "Zebra");
            statuses.Select(status => status.Order).Should().Equal(1, 2);
            statuses[0].IsActive.Should().BeFalse();
            (await db.Statuses.SingleAsync(status => status.BoardId == second.Id)).Order.Should().Be(1);
        } finally {
            await migrator.MigrateAsync();
        }
    }
}
