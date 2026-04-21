using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace KanbanCore.IntegrationTests.Fixtures
{
    public sealed class KanbanApiFactory : WebApplicationFactory<Program>
    {
        private const string JwtKey = "integration-test-signing-key-that-is-long-enough";
        private const string JwtIssuer = "KanbanApi";
        private const string JwtAudience = "KanbanClient";
        private readonly string _connectionString;

        public KanbanApiFactory(string connectionString)
        {
            _connectionString = connectionString;

            Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", _connectionString);
            Environment.SetEnvironmentVariable("Jwt__Key", JwtKey);
            Environment.SetEnvironmentVariable("Jwt__Issuer", JwtIssuer);
            Environment.SetEnvironmentVariable("Jwt__Audience", JwtAudience);
            Environment.SetEnvironmentVariable("Seeding__EnableTestUsers", "false");
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration(config =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = _connectionString,
                    ["Jwt:Key"] = JwtKey,
                    ["Jwt:Issuer"] = JwtIssuer,
                    ["Jwt:Audience"] = JwtAudience,
                    ["Seeding:EnableTestUsers"] = "false"
                });
            });
        }
    }
}
