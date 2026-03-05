using KanbanCore.Infrastructure.Persistence;
using KanbanCore.IntegrationTests.Fixtures;
using KanbanCore.IntegrationTests.Helpers;

namespace KanbanCore.IntegrationTests
{
    [Collection(IntegrationTestCollection.Name)]
    public abstract class IntegrationTestBase : IAsyncLifetime
    {
        private readonly PostgresContainerFixture _postgres;

        protected IntegrationTestBase(PostgresContainerFixture postgres)
        {
            _postgres = postgres;
        }

        protected KanbanDbContext CreateDbContext()
            => DbContextFactory.CreateKanbanDbContext(_postgres.ConnectionString);

        public async Task InitializeAsync()
        {
            await _postgres.ResetDatabaseAsync();
        }

        public Task DisposeAsync() => Task.CompletedTask;
    }
}
