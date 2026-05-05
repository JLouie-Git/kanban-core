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

        protected string ConnectionString => _postgres.ConnectionString;

        protected KanbanDbContext CreateKanbanDbContext()
            => DbContextFactory.CreateKanbanDbContext(_postgres.ConnectionString);

        protected AppDbContext CreateAppDbContext()
            => DbContextFactory.CreateAppDbContext(_postgres.ConnectionString);

        public async Task InitializeAsync()
        {
            await _postgres.ResetDatabaseAsync();
        }

        public virtual Task DisposeAsync() => Task.CompletedTask;
    }
}
