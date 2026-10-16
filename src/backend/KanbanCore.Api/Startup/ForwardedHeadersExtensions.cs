using Microsoft.AspNetCore.HttpOverrides;
using System.Net;

namespace KanbanCore.Api.Startup;

public static class ForwardedHeadersExtensions
{
    public static IServiceCollection AddApiForwardedHeaders(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor |
                ForwardedHeaders.XForwardedProto |
                ForwardedHeaders.XForwardedHost |
                ForwardedHeaders.XForwardedPrefix;
            options.ForwardLimit = 1;

            foreach (var configuredProxy in configuration
                .GetSection("ForwardedHeaders:KnownProxies")
                .Get<string[]>() ?? [])
            {
                if (!IPAddress.TryParse(configuredProxy, out var proxyAddress))
                    throw new InvalidOperationException(
                        "ForwardedHeaders:KnownProxies contains an invalid IP address.");

                options.KnownProxies.Add(proxyAddress);
            }

            foreach (var configuredNetwork in configuration
                .GetSection("ForwardedHeaders:KnownNetworks")
                .Get<string[]>() ?? [])
            {
                if (!System.Net.IPNetwork.TryParse(configuredNetwork, out var network))
                    throw new InvalidOperationException(
                        "ForwardedHeaders:KnownNetworks contains an invalid CIDR network.");

                options.KnownIPNetworks.Add(network);
            }
        });
        return services;
    }
}
