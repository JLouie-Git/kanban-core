using FluentAssertions;
using KanbanCore.IntegrationTests.Fixtures;
using KanbanCore.IntegrationTests.Helpers;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Smoke
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class MigrationsTests
    {
        private readonly PostgresContainerFixture _postgres;

        public MigrationsTests(PostgresContainerFixture postgres)
        {
            _postgres = postgres;
        }

        [Fact]
        public async Task Database_Should_BeMigrated()
        {
            await using var identity = DbContextFactory.CreateAppDbContext(_postgres.ConnectionString);
            var pendingIdentity = await identity.Database.GetPendingMigrationsAsync();

            pendingIdentity.Should().BeEmpty();

            await using var kanban = DbContextFactory.CreateKanbanDbContext(_postgres.ConnectionString);
            var pendingKanban = await kanban.Database.GetPendingMigrationsAsync();

            pendingKanban.Should().BeEmpty();
        }
    }
}
