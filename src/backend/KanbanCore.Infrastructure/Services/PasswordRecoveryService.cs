using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace KanbanCore.Infrastructure.Services;

public sealed class PasswordRecoveryService(UserManager<ApplicationUser> users,
    IAuthenticationEmailSender emailSender, ISecurityEventWriter securityEvents,
    ILogger<PasswordRecoveryService> logger, PasswordRecoveryQueue queue) : IPasswordRecoveryService
{
    public Task RequestAsync(string email, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!queue.TryEnqueue(email))
            logger.LogWarning("Password recovery queue is full; request was not queued.");
        return Task.CompletedTask;
    }

    public async Task DeliverAsync(string email, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var user = await users.FindByEmailAsync(email);
        if (user is null || !user.IsActive || !user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email))
            return;

        var token = await users.GeneratePasswordResetTokenAsync(user);
        try {
            await emailSender.SendPasswordRecoveryAsync(user.Email, user.Id, token, ct);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception) {
            logger.LogWarning("Password recovery delivery failed.");
        }
    }

    public async Task ResetAsync(string userId, string token, string newPassword, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var user = await users.FindByIdAsync(userId);
        if (user is null || !user.IsActive || !user.EmailConfirmed)
            throw new InvalidInputException("Invalid or expired password reset link.");

        // Identity validates the token and password, and atomically updates the password and security stamp.
        var result = await users.ResetPasswordAsync(user, token, newPassword);
        if (!result.Succeeded)
            throw new InvalidInputException(string.Join(", ", result.Errors.Select(e => e.Description)));

        securityEvents.Write(new(SecurityAction.PasswordChanged, SecurityOutcome.Succeeded, user.Id));
    }
}
