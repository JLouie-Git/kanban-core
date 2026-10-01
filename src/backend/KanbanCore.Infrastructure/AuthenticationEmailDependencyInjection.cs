using System.Net.Mail;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Options;
using KanbanCore.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace KanbanCore.Infrastructure;

public static class AuthenticationEmailDependencyInjection
{
    public static IServiceCollection AddAuthenticationEmail(this IServiceCollection services,
        IConfiguration configuration, bool isDevelopment)
    {
        services.AddOptions<AuthenticationEmailOptions>()
            .Bind(configuration.GetSection(AuthenticationEmailOptions.SectionName))
            .Validate(o => o.Provider == AuthenticationEmailOptions.SmtpProvider ||
                (isDevelopment && o.Provider == AuthenticationEmailOptions.DisabledProvider),
                "Select Smtp email delivery; Disabled delivery is allowed only in Development.")
            .Validate(o => IsValidLink(o.VerificationUrl, isDevelopment) &&
                IsValidLink(o.PasswordRecoveryUrl, isDevelopment),
                "Authentication email URLs must be absolute HTTPS URLs without credentials, queries or fragments; Development also permits HTTP loopback URLs.")
            .Validate(o => o.Provider != AuthenticationEmailOptions.SmtpProvider ||
                IsValidSmtp(o.Smtp, isDevelopment),
                "SMTP requires a host, valid port and sender address, paired credentials, a positive timeout up to five minutes, and TLS outside Development.")
            .ValidateOnStart();

        services.TryAddScoped<IAuthenticationEmailSender, AuthenticationEmailSender>();
        services.TryAddScoped<IEmailSender>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<AuthenticationEmailOptions>>();
            return options.Value.Provider == AuthenticationEmailOptions.DisabledProvider
                ? new DisabledEmailSender()
                : new SmtpEmailSender(options);
        });
        return services;
    }

    private static bool IsValidLink(string value, bool isDevelopment)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            return false;

        var isHttps = uri.Scheme == Uri.UriSchemeHttps;
        var isDevelopmentLoopback = isDevelopment &&
            uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
        if (!isHttps && !isDevelopmentLoopback)
            return false;

        if (!string.IsNullOrEmpty(uri.UserInfo))
            return false;

        if (!string.IsNullOrEmpty(uri.Query))
            return false;

        if (!string.IsNullOrEmpty(uri.Fragment))
            return false;

        return true;
    }

    private static bool IsValidSmtp(SmtpEmailOptions smtp, bool isDevelopment)
    {
        if (string.IsNullOrWhiteSpace(smtp.Host))
            return false;

        if (smtp.Port is <= 0 or > 65535)
            return false;

        if (!MailAddress.TryCreate(smtp.FromAddress, out var address))
            return false;

        if (address.Address != smtp.FromAddress)
            return false;

        if (!isDevelopment && !smtp.EnableSsl)
            return false;

        var hasUsername = !string.IsNullOrWhiteSpace(smtp.Username);
        var hasPassword = !string.IsNullOrWhiteSpace(smtp.Password);
        if (hasUsername != hasPassword)
            return false;

        if (smtp.DeliveryTimeout <= TimeSpan.Zero)
            return false;

        if (smtp.DeliveryTimeout > TimeSpan.FromMinutes(5))
            return false;

        return true;
    }
}
