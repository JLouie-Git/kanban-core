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
            await using var db = DbContextFactory.CreateKanbanDbContext(_postgres.ConnectionString);
            var pending = await db.Database.GetPendingMigrationsAsync();

            pending.Should().BeEmpty();
        }
    }
}
