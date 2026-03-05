using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Helpers
{
    public static class DbContextFactory
    {
        public static KanbanDbContext CreateKanbanDbContext(string connectionString)
        {
            var options = new DbContextOptionsBuilder<KanbanDbContext>()
                .UseNpgsql(connectionString, npgsql =>
                {
                    npgsql.MigrationsAssembly(typeof(KanbanDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationHistory_Kanban");
                    npgsql.EnableRetryOnFailure();
                })
                .EnableSensitiveDataLogging()
                .Options;

            return new KanbanDbContext(options);
        }

        public static AppDbContext CreateAppDbContext(string connectionString)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(connectionString, npgsql =>
                {
                    npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationHistory_Identity");
                    npgsql.EnableRetryOnFailure();
                })
                .EnableSensitiveDataLogging()
                .Options;

            return new AppDbContext(options);
        }
    }
}
