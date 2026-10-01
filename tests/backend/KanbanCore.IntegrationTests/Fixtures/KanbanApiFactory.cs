using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KanbanCore.IntegrationTests.Fixtures
{
    public sealed class KanbanApiFactory : WebApplicationFactory<Program>
    {
        private const string JwtKey = "integration-test-signing-key-that-is-long-enough";
        private const string JwtIssuer = "KanbanApi";
        private const string JwtAudience = "KanbanClient";
        private const string DefaultAdminUsername = "Administrator";
        private const string DefaultAdminEmail = "admin@local.test";
        private const string DefaultAdminPassword = "Admin:12345!";
        private readonly string _connectionString;
        private readonly string _environmentName;
        private readonly IReadOnlyDictionary<string, string?> _configurationOverrides;

        public KanbanApiFactory(
            string connectionString,
            string environmentName = "Development",
            IReadOnlyDictionary<string, string?>? configurationOverrides = null)
        {
            _connectionString = connectionString;
            _environmentName = environmentName;
            _configurationOverrides = configurationOverrides ?? new Dictionary<string, string?>();

            Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", _connectionString);
            Environment.SetEnvironmentVariable("Jwt__Key", JwtKey);
            Environment.SetEnvironmentVariable("Jwt__Issuer", JwtIssuer);
            Environment.SetEnvironmentVariable("Jwt__Audience", JwtAudience);
            Environment.SetEnvironmentVariable("Seeding__EnableTestUsers", "false");
            Environment.SetEnvironmentVariable("Seeding__DefaultAdmin__Enabled", "true");
            Environment.SetEnvironmentVariable("Seeding__DefaultAdmin__Username", DefaultAdminUsername);
            Environment.SetEnvironmentVariable("Seeding__DefaultAdmin__Email", DefaultAdminEmail);
            Environment.SetEnvironmentVariable("Seeding__DefaultAdmin__Password", DefaultAdminPassword);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(_environmentName);
            builder.ConfigureServices(services =>
                services.Replace(ServiceDescriptor.Scoped<IEmailSender, DisabledEmailSender>()));
            builder.ConfigureAppConfiguration(config =>
            {
                var testConfiguration = new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = _connectionString,
                    ["Jwt:Key"] = JwtKey,
                    ["Authentication:Email:Provider"] = "Smtp",
                    ["Authentication:Email:VerificationUrl"] = "https://app.example.test/verify-email",
                    ["Authentication:Email:PasswordRecoveryUrl"] = "https://app.example.test/reset-password",
                    ["Authentication:Email:Smtp:Host"] = "smtp.example.test",
                    ["Authentication:Email:Smtp:FromAddress"] = "accounts@example.test",
                    ["Jwt:Issuer"] = JwtIssuer,
                    ["Jwt:Audience"] = JwtAudience,
                    ["Seeding:EnableTestUsers"] = "false",
                    ["Seeding:DefaultAdmin:Enabled"] = "true",
                    ["Seeding:DefaultAdmin:Username"] = DefaultAdminUsername,
                    ["Seeding:DefaultAdmin:Email"] = DefaultAdminEmail,
                    ["Seeding:DefaultAdmin:Password"] = DefaultAdminPassword
                };

                if (_environmentName == "Production")
                    testConfiguration["AllowedHosts"] = "localhost";

                foreach (var (key, value) in _configurationOverrides)
                    testConfiguration[key] = value;

                config.AddInMemoryCollection(testConfiguration);
            });
        }
    }
}
