using System.Net;
using FluentAssertions;
using KanbanCore.Api.Options;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;

namespace KanbanCore.IntegrationTests.Api;

public class ProductionTransportTests
{
    private static IHost CreateServer(string hosts = "api.example.test", bool proxyHsts = false)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AllowedHosts"] = hosts,
            ["Hsts:ManagedByProxy"] = proxyHsts.ToString()
        }).Build();
        return new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
            .ConfigureServices(services =>
            {
                services.AddProductionTransport(configuration);
                services.Configure<ForwardedHeadersOptions>(options =>
                {
                    options.ForwardedHeaders = ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
                    options.KnownProxies.Add(IPAddress.Parse("192.0.2.10"));
                });
            })
            .Configure(app =>
            {
                app.UseExceptionHandler(errorApp =>
                {
                    errorApp.UseProductionHsts(configuration);
                    errorApp.Run(context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                        return context.Response.WriteAsync("Handled error");
                    });
                });
                app.Use(async (context, next) =>
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(
                        context.Request.Headers["Test-Remote-IP"].FirstOrDefault() ?? "192.0.2.10");
                    await next(context);
                });
                app.UseForwardedHeaders();
                app.UseProductionTransport(configuration);
                app.Run(context => context.Request.Path == "/error"
                    ? throw new InvalidOperationException("Test error")
                    : context.Response.WriteAsync("OK"));
            })).Start();
    }

    [Theory]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("api.example.test;*")]
    [InlineData("https://api.example.test")]
    [InlineData("api.example.test:443")]
    public void InvalidHosts_ShouldFail(string hosts)
    {
        Action start = () => { using var server = CreateServer(hosts); };
        start.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public async Task Http_ShouldRedirectToPublicHttpsPort()
    {
        using var server = CreateServer();
        using var response = await server.GetTestClient().GetAsync("http://api.example.test/api/test?q=1");
        response.StatusCode.Should().Be(HttpStatusCode.TemporaryRedirect);
        response.Headers.Location.Should().Be(new Uri("https://api.example.test/api/test?q=1"));
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("[::]")]
    [InlineData("::")]
    [InlineData("[0:0:0:0:0:0:0:0]")]
    [InlineData("0:0:0:0:0:0:0:0")]
    public void WildcardIpHosts_ShouldFailAloneAndInMixedAllowlists(string wildcardHost)
    {
        foreach (var hosts in new[] { wildcardHost, $"api.example.test;{wildcardHost}", $"{wildcardHost};api.example.test" })
        {
            Action start = () => { using var server = CreateServer(hosts); };
            start.Should().Throw<OptionsValidationException>();
        }
    }

    [Theory]
    [InlineData("api.example.test;second.example.test", "api.example.test")]
    [InlineData("192.0.2.20", "192.0.2.20")]
    [InlineData("[2001:db8::20]", "[2001:db8::20]")]
    public async Task ExplicitHosts_ShouldRemainAllowed(string hosts, string requestHost)
    {
        using var server = CreateServer(hosts);
        using var response = await server.GetTestClient().GetAsync($"https://{requestHost}/");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Hsts_ShouldHaveOneConfiguredOwner(bool proxyHsts)
    {
        using var server = CreateServer(proxyHsts: proxyHsts);
        using var response = await server.GetTestClient().GetAsync("https://api.example.test/");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.Contains("Strict-Transport-Security").Should().Be(!proxyHsts);
        if (!proxyHsts)
            response.Headers.GetValues("Strict-Transport-Security").Should().Equal("max-age=2592000");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task HandledHttpsError_ShouldPreserveHstsOwnership(bool proxyHsts, bool forwardedHttps)
    {
        using var server = CreateServer(proxyHsts: proxyHsts);
        var scheme = forwardedHttps ? "http" : "https";
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{scheme}://api.example.test/error");
        if (forwardedHttps)
            request.Headers.Add("X-Forwarded-Proto", "https");

        using var response = await server.GetTestClient().SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await response.Content.ReadAsStringAsync()).Should().Be("Handled error");
        response.Headers.Contains("Strict-Transport-Security").Should().Be(!proxyHsts);
        if (!proxyHsts)
            response.Headers.GetValues("Strict-Transport-Security").Should().Equal("max-age=2592000");
    }

    [Theory]
    [InlineData("192.0.2.10", "api.example.test", HttpStatusCode.OK)]
    [InlineData("192.0.2.10", "evil.example.test", HttpStatusCode.BadRequest)]
    [InlineData("192.0.2.11", "api.example.test", HttpStatusCode.TemporaryRedirect)]
    public async Task ForwardedHeaders_ShouldRespectProxyTrustAndHostAllowlist(
        string remoteIp, string forwardedHost, HttpStatusCode expected)
    {
        using var server = CreateServer();
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://api.example.test/");
        request.Headers.Add("Test-Remote-IP", remoteIp);
        request.Headers.Add("X-Forwarded-Proto", "https");
        request.Headers.Add("X-Forwarded-Host", forwardedHost);
        using var response = await server.GetTestClient().SendAsync(request);
        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task UnknownHost_ShouldBeRejectedBeforeRedirect()
    {
        using var server = CreateServer();
        using var response = await server.GetTestClient().GetAsync("http://evil.example.test/");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Headers.Location.Should().BeNull();
    }
}

