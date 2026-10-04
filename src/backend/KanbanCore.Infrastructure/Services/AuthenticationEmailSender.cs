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
            "Verify your KanbanCore email", "Verify your email address", false, cancellationToken);

    public Task SendPasswordRecoveryAsync(string email, string userId, string token,
        CancellationToken cancellationToken = default) =>
        SendAsync(email, userId, token, options.Value.PasswordRecoveryUrl,
            "Reset your KanbanCore password", "Reset your password", true, cancellationToken);

    private Task SendAsync(string email, string userId, string token, string endpoint,
        string subject, string instruction, bool useFragment, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();

        var parameters = new Dictionary<string, string?> {
            ["userId"] = userId,
            ["token"] = token
        };

        string link;

        if (useFragment) {
            var encodedParameters = QueryHelpers.AddQueryString(string.Empty, parameters)[1..];
            link = endpoint + "#" + encodedParameters;
        } else {
            link = QueryHelpers.AddQueryString(endpoint, parameters);
        }
        var message = new EmailMessage(email, subject,
            $"{instruction} using this link:\n{link}\n\nIf you did not request this email, you can ignore it.");
        return emailSender.SendAsync(message, cancellationToken);
    }
}
