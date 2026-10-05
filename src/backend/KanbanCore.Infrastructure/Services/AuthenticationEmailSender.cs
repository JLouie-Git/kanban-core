using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Options;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace KanbanCore.Infrastructure.Services;

public sealed class AuthenticationEmailSender(
    IEmailSender emailSender,
    IOptions<AuthenticationEmailOptions> options) : IAuthenticationEmailSender
{
    public Task SendEmailVerificationAsync(string email, string userId, string token,
        CancellationToken cancellationToken = default) =>
        SendAsync(email, userId, token, options.Value.VerificationUrl,
            "Verify your KanbanCore email", "Verify your email address", cancellationToken);

    public Task SendPasswordRecoveryAsync(string email, string userId, string token,
        CancellationToken cancellationToken = default) =>
        SendAsync(email, userId, token, options.Value.PasswordRecoveryUrl,
            "Reset your KanbanCore password", "Reset your password", cancellationToken);

    private Task SendAsync(string email, string userId, string token, string endpoint,
        string subject, string instruction, CancellationToken cancellationToken)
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
        var message = new EmailMessage(email, subject,
            $"{instruction} using this link:\n{link}\n\nIf you did not request this email, you can ignore it.");
        return emailSender.SendAsync(message, cancellationToken);
    }
}
