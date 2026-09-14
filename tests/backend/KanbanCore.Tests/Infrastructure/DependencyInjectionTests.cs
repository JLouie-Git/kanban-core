using KanbanCore.Infrastructure.Options;
using FluentAssertions;
using KanbanCore.Infrastructure;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace KanbanCore.Tests.Infrastructure
{
    public sealed class DependencyInjectionTests
    {
        [Theory]
        [InlineData(null, 14)]
        [InlineData("7", 7)]
        [InlineData("365", 365)]
        public void AddInfrastructure_ShouldBindRefreshTokenLifetime(string? configuredDays, int expectedDays)
        {
            using var provider = CreateProvider(configuredDays);

            provider.GetRequiredService<IOptions<RefreshTokenOptions>>()
                .Value.LifetimeDays.Should().Be(expectedDays);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-1")]
        [InlineData("366")]
        public void AddInfrastructure_ShouldRejectInvalidRefreshTokenLifetimeOnStartup(string configuredDays)
        {
            using var provider = CreateProvider(configuredDays);

            var validate = () => provider.GetRequiredService<IStartupValidator>().Validate();

            validate.Should().Throw<OptionsValidationException>();
        }

        private static ServiceProvider CreateProvider(string? configuredDays)
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Host=localhost;Database=kanban;Username=kanban;Password=kanban"
            };
            if (configuredDays is not null)
                settings["Authentication:RefreshToken:LifetimeDays"] = configuredDays;
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
            var services = new ServiceCollection();
            services.AddInfrastructure(configuration);
            return services.BuildServiceProvider();
        }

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
