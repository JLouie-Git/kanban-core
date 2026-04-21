using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace KanbanCore.IntegrationTests.Fixtures
{
    public sealed class KanbanApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _connectionString;

        public KanbanApiFactory(string connectionString)
        {
            _connectionString = connectionString;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration(config =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = _connectionString,
                    ["Jwt:Key"] = "integration-test-signing-key-that-is-long-enough",
                    ["Jwt:Issuer"] = "KanbanApi",
                    ["Jwt:Audience"] = "KanbanClient",
                    ["Seeding:EnableTestUsers"] = "false"
                });
            });
        }
    }
}
