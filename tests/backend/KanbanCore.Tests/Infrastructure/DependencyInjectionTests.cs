using FluentAssertions;
using KanbanCore.Infrastructure;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace KanbanCore.Tests.Infrastructure
{
    public sealed class DependencyInjectionTests
    {
        [Fact]
        public void AddInfrastructure_ShouldEnableRetryingExecutionStrategiesForProductionContexts()
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] =
                        "Host=localhost;Database=kanban;Username=kanban;Password=kanban"
                })
                .Build();
            var services = new ServiceCollection();

            services.AddInfrastructure(configuration);

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var appStrategy = scope.ServiceProvider
                .GetRequiredService<AppDbContext>()
                .Database
                .CreateExecutionStrategy();
            var kanbanStrategy = scope.ServiceProvider
                .GetRequiredService<KanbanDbContext>()
                .Database
                .CreateExecutionStrategy();

            appStrategy.RetriesOnFailure.Should().BeTrue();
            kanbanStrategy.RetriesOnFailure.Should().BeTrue();
        }
    }
}
