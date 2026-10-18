using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Infrastructure.Services;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KanbanCore.IntegrationTests.Api;

public sealed class RegistrationMailpitTests(PostgresContainerFixture postgres) : ApiEndpointTestBase(postgres)
{
    [Fact]
    public async Task Registration_CanResendAfterAWrongCode_AndVerifyTheNewCodeDeliveredThroughRealSmtp()
    {
        await using var mailpit = new ContainerBuilder("axllent/mailpit:v1.27")
            .WithPortBinding(1025, true)
            .WithPortBinding(8025, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(1025))
            .Build();
        await mailpit.StartAsync();
        await using var baseFactory = new KanbanApiFactory(ConnectionString, configurationOverrides: new Dictionary<string, string?> {
            ["Authentication:Email:Smtp:Host"] = mailpit.Hostname,
            ["Authentication:Email:Smtp:Port"] = mailpit.GetMappedPublicPort(1025).ToString(),
            ["Authentication:Email:Smtp:EnableSsl"] = "false",
            ["Authentication:Email:Smtp:Username"] = "",
            ["Authentication:Email:Smtp:Password"] = ""
        });
        var clock = new RegistrationClock();
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => {
            services.Replace(ServiceDescriptor.Scoped<IEmailSender, SmtpEmailSender>());
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("Origin", "http://localhost:5173");
        var session = await PostJsonAsync<RegistrationStatus>(client, "/api/auth/register", new { email = "smtp@example.test" });
        using var inbox = new HttpClient { BaseAddress = new Uri($"http://{mailpit.Hostname}:{mailpit.GetMappedPublicPort(8025)}") };
        using var message = await ReadLatestMessageAsync(inbox);
        message.RootElement.GetProperty("To")[0].GetProperty("Address").GetString().Should().Be("smtp@example.test");
        var code = Regex.Match(message.RootElement.GetProperty("Text").GetString()!, @"\b\d{6}\b").Value;
        code.Should().HaveLength(6);
        var route = $"/api/auth/register/{session.RegistrationId}";
        using var wrongCode = await client.PostAsJsonAsync(route + "/verify", new { otp = code == "000000" ? "000001" : "000000" });
        wrongCode.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var earlyResend = await client.PostAsync(route + "/resend", null);
        earlyResend.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var earlyError = await earlyResend.Content.ReadFromJsonAsync<JsonElement>();
        earlyError.GetProperty("error").GetString().Should().Contain("hasn't expired yet");
        clock.Advance(TimeSpan.FromMinutes(3));
        using var resent = await client.PostAsync(route + "/resend", null);
        resent.StatusCode.Should().Be(HttpStatusCode.OK);
        using var replacement = await ReadLatestMessageAsync(inbox, message.RootElement.GetProperty("ID").GetString());
        var replacementCode = Regex.Match(replacement.RootElement.GetProperty("Text").GetString()!, @"\b\d{6}\b").Value;
        replacementCode.Should().HaveLength(6).And.NotBe(code);
        using var verify = await client.PostAsJsonAsync(route + "/verify", new { otp = replacementCode });
        verify.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var complete = await client.PostAsJsonAsync($"/api/auth/register/{session.RegistrationId}/complete", new { username = "smtp-user", password = Password });
        complete.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await LoginAsync(client, "smtp-user", Password)).Token.Should().NotBeNullOrEmpty();
    }

    private static async Task<JsonDocument> ReadLatestMessageAsync(HttpClient inbox, string? previousMessageId = null)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true) {
            using var response = await inbox.GetAsync("/api/v1/message/latest", deadline.Token);
            if (response.StatusCode != HttpStatusCode.NotFound) {
                response.EnsureSuccessStatusCode();
                var message = await response.Content.ReadFromJsonAsync<JsonDocument>(deadline.Token);
                if (message is not null && message.RootElement.GetProperty("ID").GetString() != previousMessageId)
                    return message;
                message?.Dispose();
            }
            await Task.Delay(TimeSpan.FromMilliseconds(50), deadline.Token);
        }
    }

    private sealed class RegistrationClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan duration) => _now += duration;
    }
}
