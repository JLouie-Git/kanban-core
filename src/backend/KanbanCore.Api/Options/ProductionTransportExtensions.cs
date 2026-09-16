using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.HttpsPolicy;

namespace KanbanCore.Api.Options;

public static class ProductionTransportExtensions
{
    private const int DefaultHttpsPort = 443;
    private const int HstsMaxAgeDays = 30;

    public static IServiceCollection AddProductionTransport(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HostFilteringOptions>()
            .Configure(options =>
            {
                options.AllowedHosts = (configuration["AllowedHosts"] ?? "")
                    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                options.AllowEmptyHosts = false;
            })
            .Validate(options => options.AllowedHosts.Count > 0 &&
                options.AllowedHosts.All(host => !host.Contains('*') &&
                    Uri.CheckHostName(host) != UriHostNameType.Unknown),
                "Production AllowedHosts must contain explicit hostnames separated by semicolons, without wildcards, schemes, or ports.")
            .ValidateOnStart();

        services.AddOptions<HttpsRedirectionOptions>()
            .Configure(options => options.HttpsPort =
                configuration.GetValue<int?>("HttpsRedirection:HttpsPort") ?? DefaultHttpsPort)
            .Validate(options => options.HttpsPort is > 0 and <= 65535,
                "HttpsRedirection:HttpsPort must be a valid TCP port.")
            .ValidateOnStart();

        services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(HstsMaxAgeDays));
        return services;
    }

    public static IApplicationBuilder UseProductionTransport(
        this IApplicationBuilder app, IConfiguration configuration)
    {
        // Recheck the effective public host after trusted forwarded headers are applied.
        app.UseHostFiltering();
        app.UseProductionHsts(configuration);
        app.UseHttpsRedirection();
        return app;
    }

    public static IApplicationBuilder UseProductionHsts(
        this IApplicationBuilder app, IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>("Hsts:ManagedByProxy"))
            app.UseHsts();
        return app;
    }
}
