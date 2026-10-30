using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace KanbanCore.Infrastructure.Services;

public sealed class PasswordRecoveryService(
    UserManager<ApplicationUser> users,
    AppDbContext db,
    IAuthenticationEmailSender emailSender,
    ISecurityEventWriter securityEvents,
    ILogger<PasswordRecoveryService> logger,
    PasswordRecoveryQueue queue) : IPasswordRecoveryService
{
    public Task RequestAsync(string email, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!queue.TryEnqueue(email))
            logger.LogWarning("Password recovery queue is full; request was not queued.");
        securityEvents.Write(new(SecurityAction.PasswordRecoveryRequested, SecurityOutcome.Succeeded));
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

    public async Task ResetAsync(
        string userId,
        string token,
        string newPassword,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var user = await users.FindByIdAsync(userId);
        if (user is null || !user.IsActive || !user.EmailConfirmed) {
            securityEvents.Write(new(SecurityAction.PasswordResetRejected, SecurityOutcome.Rejected));
            throw new InvalidInputException("Unable to reset your password with the provided details.");
        }

        // Identity validates the token and password, and atomically updates the password and security stamp.
        var passwordChanged = user.PasswordHash is null ||
            users.PasswordHasher.VerifyHashedPassword(user, user.PasswordHash, newPassword) == PasswordVerificationResult.Failed;
        IdentityResult result;
        if (passwordChanged) {
            result = await UserAccountActivity.ExecuteIdentityChangeAsync(
                db,
                ActivityEventType.UserAccountPasswordChanged,
                user.Id,
                operation: () => users.ResetPasswordAsync(user, token, newPassword));
        } else {
            result = await users.ResetPasswordAsync(user, token, newPassword);
        }
        if (!result.Succeeded) {
            securityEvents.Write(new(SecurityAction.PasswordResetRejected, SecurityOutcome.Rejected));
            throw new InvalidInputException("Unable to reset your password with the provided details.");
        }

        securityEvents.Write(new(SecurityAction.PasswordChanged, SecurityOutcome.Succeeded, user.Id));
    }
}
