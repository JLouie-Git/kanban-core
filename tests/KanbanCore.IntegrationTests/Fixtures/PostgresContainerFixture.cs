using KanbanCore.IntegrationTests.Helpers;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Respawn;
using Testcontainers.PostgreSql;

namespace KanbanCore.IntegrationTests.Fixtures
{
    public sealed class PostgresContainerFixture : IAsyncLifetime
    {
        private readonly PostgreSqlContainer _container;
        private Respawner? _respawner;

        public string ConnectionString => _container.GetConnectionString();

        public PostgresContainerFixture()
        {
#pragma warning disable CS0618 // Type or member is obsolete
            _container = new PostgreSqlBuilder()
                .WithImage("postgres:16-alpine")
                .WithDatabase("kanbancore_tests")
                .WithUsername("postgres")
                .WithPassword("postgres")
                .WithCleanUp(true)
                .Build();
#pragma warning restore CS0618 // Type or member is obsolete
        }

        public async Task InitializeAsync()
        {
            await _container.StartAsync();

            await using (var db = DbContextFactory.CreateKanbanDbContext(ConnectionString))
            {
                await db.Database.MigrateAsync();
            }

            await using var conn = new NpgsqlConnection(ConnectionString);
            await conn.OpenAsync();

            _respawner = await Respawner.CreateAsync(conn, new RespawnerOptions
            {
                DbAdapter = DbAdapter.Postgres,
                SchemasToInclude = ["public"],
                TablesToIgnore = ["__EFMigrationHistory_Kanban"]
            });
        }

        public async Task ResetDatabaseAsync()
        {
            if (_respawner is null)
                throw new InvalidOperationException("Respawner not initialized.");

            await using var conn = new NpgsqlConnection(ConnectionString);
            await conn.OpenAsync();
            await _respawner.ResetAsync(conn);
        }

        public async Task DisposeAsync()
        {
            await _container.DisposeAsync();
        }
    }
}
