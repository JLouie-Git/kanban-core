using System.Net;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Options;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace KanbanCore.Infrastructure.Services;

public sealed class AuthenticationEmailSender : IAuthenticationEmailSender
{
    private readonly IEmailSender _emailSender;
    private readonly IOptions<AuthenticationEmailOptions> _options;

    public AuthenticationEmailSender(IEmailSender emailSender, IOptions<AuthenticationEmailOptions> options)
    {
        _emailSender = emailSender;
        _options = options;
    }

    public Task SendEmailVerificationAsync(
        string email,
        string userId,
        string token,
        CancellationToken cancellationToken = default) =>
        SendAsync(email, userId, token, _options.Value.VerificationUrl,
            "Verify your KanbanCore email", "Verify your email address", cancellationToken);

    public Task SendPasswordRecoveryAsync(
        string email,
        string userId,
        string token,
        CancellationToken cancellationToken = default) =>
        SendAsync(email, userId, token, _options.Value.PasswordRecoveryUrl,
            "Reset your KanbanCore password", "Reset your password", cancellationToken);

    private Task SendAsync(
        string email,
        string userId,
        string token,
        string endpoint,
        string subject,
        string instruction,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();

        var parameters = new Dictionary<string, string?> {
            ["userId"] = userId,
            ["token"] = token
        };

        // Fragments are excluded from HTTP request targets and referrers.
        var encodedParameters = QueryHelpers.AddQueryString(string.Empty, parameters)[1..];
        var link = endpoint + "#" + encodedParameters;
        var encodedLink = WebUtility.HtmlEncode(link);
        var encodedInstruction = WebUtility.HtmlEncode(instruction);
        var htmlBody = $"""
            <!doctype html>
            <html lang="en">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"></head>
            <body style="margin:0;padding:24px;background-color:#f3f4f6;font-family:Arial,sans-serif;color:#111827;">
              <div style="max-width:480px;margin:0 auto;padding:32px;background-color:#ffffff;border-radius:8px;">
                <p style="font-weight:bold;">KanbanCore</p>
                <h1 style="font-size:24px;">{encodedInstruction}</h1>
                <p>Use the button below to continue.</p>
                <p style="margin:28px 0;">
                  <a href="{encodedLink}" style="display:inline-block;padding:14px 24px;background-color:#0f766e;border-radius:6px;color:#ffffff;text-decoration:none;font-weight:bold;">{encodedInstruction}</a>
                </p>
                <p style="font-size:14px;color:#4b5563;">If you did not request this email, you can ignore it.</p>
              </div>
            </body>
            </html>
            """;
        var message = new EmailMessage(
            email,
            subject,
            $"{instruction} using this link:\n{link}\n\nIf you did not request this email, you can ignore it.",
            htmlBody);
        return _emailSender.SendAsync(message, cancellationToken);
    }
}
