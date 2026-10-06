using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure;
using KanbanCore.Infrastructure.Options;
using KanbanCore.Infrastructure.Services;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Moq;

namespace KanbanCore.Tests.Infrastructure;

public sealed class AuthenticationEmailTests
{
    [Theory]
    [InlineData(true, "verify", "Verify your KanbanCore email")]
    [InlineData(false, "recover", "Reset your KanbanCore password")]
    public async Task Send_ShouldDeliverConfiguredLinkWithLosslessTokenEncoding(
        bool verification, string path, string subject)
    {
        var delivery = new Mock<IEmailSender>();
        EmailMessage? sent = null;
        using var cancellation = new CancellationTokenSource();
        delivery.Setup(x => x.SendAsync(It.IsAny<EmailMessage>(), cancellation.Token))
            .Callback<EmailMessage, CancellationToken>((message, _) => sent = message)
            .Returns(Task.CompletedTask);
        var sender = new AuthenticationEmailSender(delivery.Object, Options.Create(new AuthenticationEmailOptions
        {
            VerificationUrl = "https://app.example.test/kanban/verify",
            PasswordRecoveryUrl = "https://app.example.test/kanban/recover"
        }));
        const string token = "a+/=&?# ü";
        const string userId = "user&other=value";

        if (verification)
            await sender.SendEmailVerificationAsync("member@example.test", userId, token, cancellation.Token);
        else
            await sender.SendPasswordRecoveryAsync("member@example.test", userId, token, cancellation.Token);

        sent.Should().NotBeNull();
        sent!.Recipient.Should().Be("member@example.test");
        sent.Subject.Should().Be(subject);
        var link = new Uri(sent.Body.Split('\n')[1]);
        link.GetLeftPart(UriPartial.Path).Should().Be($"https://app.example.test/kanban/{path}");
        link.Query.Should().BeEmpty();
        var encodedParameters = link.Fragment[1..];
        var query = QueryHelpers.ParseQuery(encodedParameters);
        query["userId"].ToString().Should().Be(userId);
        query["token"].ToString().Should().Be(token);
        query.Should().HaveCount(2);
        sent.HtmlBody.Should().Contain($"href=\"{System.Net.WebUtility.HtmlEncode(link.OriginalString)}\"");
        sent.HtmlBody.Should().Contain(verification ? ">Verify your email address</a>" : ">Reset your password</a>");
        sent.HtmlBody.Should().NotContain($">{link.OriginalString}</a>");
        delivery.VerifyAll();
    }

    [Fact]
    public async Task Send_ShouldPropagateDeliveryFailure()
    {
        var delivery = new Mock<IEmailSender>();
        delivery.Setup(x => x.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Delivery unavailable"));
        var sender = new AuthenticationEmailSender(delivery.Object,
            Options.Create(new AuthenticationEmailOptions { VerificationUrl = "https://app.example.test/verify" }));

        var send = () => sender.SendEmailVerificationAsync("member@example.test", "user", "token");

        await send.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Send_ShouldHonorCancellationBeforeDelivery()
    {
        var delivery = new Mock<IEmailSender>(MockBehavior.Strict);
        var sender = new AuthenticationEmailSender(delivery.Object, Options.Create(new AuthenticationEmailOptions()));
        var send = () => sender.SendPasswordRecoveryAsync("member@example.test", "user", "token", new CancellationToken(true));

        await send.Should().ThrowAsync<OperationCanceledException>();
        delivery.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true, "Disabled", "http://localhost:5173/verify", true)]
    [InlineData(false, "Disabled", "https://app.example.test/verify", false)]
    [InlineData(false, "Smtp", "https://app.example.test/verify", true)]
    [InlineData(false, "Unknown", "https://app.example.test/verify", false)]
    [InlineData(false, "Smtp", "http://app.example.test/verify", false)]
    [InlineData(true, "Disabled", "http://app.example.test/verify", false)]
    [InlineData(true, "Disabled", "/verify", false)]
    [InlineData(false, "Smtp", "https://app.example.test/verify?token=old", false)]
    [InlineData(false, "Smtp", "https://app.example.test/verify#fragment", false)]
    [InlineData(false, "Smtp", "https://name:secret@app.example.test/verify", false)]
    public void Registration_ShouldValidateProviderAndUrlsOnStartup(
        bool development, string providerName, string url, bool valid)
    {
        using var provider = CreateProvider(development, new Dictionary<string, string?>
        {
            ["Authentication:Email:Provider"] = providerName,
            ["Authentication:Email:VerificationUrl"] = url
        });
        var validate = () => provider.GetRequiredService<IStartupValidator>().Validate();

        if (valid)
            validate.Should().NotThrow();
        else
            validate.Should().Throw<OptionsValidationException>();
    }

    [Theory]
    [InlineData("Host", "")]
    [InlineData("Port", "0")]
    [InlineData("Port", "65536")]
    [InlineData("FromAddress", "invalid")]
    [InlineData("EnableSsl", "false")]
    [InlineData("Username", "unpaired")]
    [InlineData("Password", "unpaired")]
    [InlineData("DeliveryTimeout", "00:00:00")]
    [InlineData("DeliveryTimeout", "00:06:00")]
    public void Registration_ShouldRejectInvalidSmtpConfiguration(string setting, string value)
    {
        using var provider = CreateProvider(false, new Dictionary<string, string?>
        {
            [$"Authentication:Email:Smtp:{setting}"] = value
        });
        var validate = () => provider.GetRequiredService<IStartupValidator>().Validate();
        validate.Should().Throw<OptionsValidationException>();
    }

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("-00:01:00")]
    public void Registration_ShouldRejectNonPositiveTokenLifetime(string value)
    {
        using var provider = CreateProvider(false, new Dictionary<string, string?>
        {
            ["Authentication:Email:TokenLifetime"] = value
        });
        var validate = () => provider.GetRequiredService<IStartupValidator>().Validate();
        validate.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void Registration_ShouldRejectMissingConfiguration()
    {
        var services = new ServiceCollection();
        services.AddAuthenticationEmail(new ConfigurationBuilder().Build(), false);
        using var provider = services.BuildServiceProvider();
        var validate = () => provider.GetRequiredService<IStartupValidator>().Validate();
        validate.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void Registration_ShouldRejectInvalidRecoveryUrl()
    {
        using var provider = CreateProvider(false, new Dictionary<string, string?>
        {
            ["Authentication:Email:PasswordRecoveryUrl"] = "/reset-password"
        });
        var validate = () => provider.GetRequiredService<IStartupValidator>().Validate();
        validate.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public async Task Registration_ShouldAllowMockDeliveryWithoutConnectingToSmtp()
    {
        var delivery = new Mock<IEmailSender>();
        delivery.Setup(x => x.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        using var provider = CreateProvider(false, new Dictionary<string, string?>(), delivery.Object);
        provider.GetRequiredService<IStartupValidator>().Validate();
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IAuthenticationEmailSender>()
            .SendPasswordRecoveryAsync("member@example.test", "user", "token");

        delivery.Verify(x => x.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Registration_ShouldAllowReplacementBeforeRegistrationWithoutSmtpSettings()
    {
        var delivery = new Mock<IEmailSender>();
        delivery.Setup(x => x.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var services = new ServiceCollection();
        services.AddSingleton(delivery.Object);
        services.AddAuthenticationEmail(CreateReplacementConfiguration(), false);
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IStartupValidator>().Validate();
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IAuthenticationEmailSender>()
            .SendEmailVerificationAsync("member@example.test", "user", "token");

        delivery.Verify(x => x.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Registration_ShouldAllowReplacementAfterRegistrationWithoutSmtpSettings()
    {
        var delivery = new Mock<IEmailSender>();
        delivery.Setup(x => x.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var services = new ServiceCollection();
        services.AddAuthenticationEmail(CreateReplacementConfiguration(), false);
        services.Replace(ServiceDescriptor.Singleton(delivery.Object));
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IStartupValidator>().Validate();
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IAuthenticationEmailSender>()
            .SendPasswordRecoveryAsync("member@example.test", "user", "token");

        delivery.Verify(x => x.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Registration_ShouldStillValidateLinksWithReplacementDelivery()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Mock.Of<IEmailSender>());
        services.AddAuthenticationEmail(CreateReplacementConfiguration("http://app.example.test/verify"), false);
        using var provider = services.BuildServiceProvider();

        var validate = () => provider.GetRequiredService<IStartupValidator>().Validate();

        validate.Should().Throw<OptionsValidationException>();
    }

    private static IConfiguration CreateReplacementConfiguration(
        string verificationUrl = "https://app.example.test/verify") =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Email:VerificationUrl"] = verificationUrl,
            ["Authentication:Email:PasswordRecoveryUrl"] = "https://app.example.test/recover"
        }).Build();

    [Fact]
    public async Task Development_ShouldResolveDisabledDeliveryWithoutSmtpSettings()
    {
        using var provider = CreateProvider(true, new Dictionary<string, string?>
        {
            ["Authentication:Email:Provider"] = "Disabled",
            ["Authentication:Email:Smtp:Host"] = "",
            ["Authentication:Email:Smtp:FromAddress"] = ""
        });
        provider.GetRequiredService<IStartupValidator>().Validate();
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<IEmailSender>().Should().BeOfType<DisabledEmailSender>();
        await scope.ServiceProvider.GetRequiredService<IAuthenticationEmailSender>()
            .SendEmailVerificationAsync("member@example.test", "user", "token");
    }

    private static ServiceProvider CreateProvider(bool development,
        Dictionary<string, string?> overrides, IEmailSender? delivery = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Authentication:Email:Provider"] = "Smtp",
            ["Authentication:Email:VerificationUrl"] = "https://app.example.test/verify",
            ["Authentication:Email:PasswordRecoveryUrl"] = "https://app.example.test/recover",
            ["Authentication:Email:Smtp:Host"] = "smtp.example.test",
            ["Authentication:Email:Smtp:FromAddress"] = "accounts@example.test"
        };
        foreach (var (key, value) in overrides)
            settings[key] = value;
        var services = new ServiceCollection();
        if (delivery is not null)
            services.AddSingleton(delivery);
        services.AddAuthenticationEmail(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), development);
        return services.BuildServiceProvider();
    }
}
