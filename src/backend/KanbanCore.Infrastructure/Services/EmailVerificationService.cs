using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace KanbanCore.Infrastructure.Services;

public sealed class EmailVerificationService(
    UserManager<ApplicationUser> users,
    AppDbContext db,
    IAuthenticationEmailSender emailSender,
    ILogger<EmailVerificationService> logger,
    ISecurityEventWriter securityEvents) : IEmailVerificationService
{
    public async Task RequestAsync(string userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        securityEvents.Write(new(SecurityAction.EmailVerificationRequested, SecurityOutcome.Succeeded));

        var user = await users.FindByIdAsync(userId);
        if (user is null || !user.IsActive || user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email))
            return;

        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        try {
            await emailSender.SendEmailVerificationAsync(user.Email, user.Id, token, cancellationToken);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception) {
            logger.LogWarning("Email verification delivery failed.");
        }
    }

    public async Task<bool> ConfirmAsync(string userId, string token, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByIdAsync(userId);
        if (user is null || !user.IsActive) {
            securityEvents.Write(new(SecurityAction.EmailVerificationConfirmed, SecurityOutcome.Rejected));
            return false;
        }

        // Validate even for confirmed accounts, so arbitrary tokens never produce a success response.
        var tokenIsValid = await users.VerifyUserTokenAsync(
            user,
            users.Options.Tokens.EmailConfirmationTokenProvider,
            UserManager<ApplicationUser>.ConfirmEmailTokenPurpose,
            token);

        if (!tokenIsValid) {
            securityEvents.Write(new(SecurityAction.EmailVerificationConfirmed, SecurityOutcome.Rejected));
            return false;
        }

        if (user.EmailConfirmed) {
            securityEvents.Write(new(SecurityAction.EmailVerificationConfirmed, SecurityOutcome.NoChange, user.Id));
            return true;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = await UserAccountActivity.ExecuteIdentityChangeAsync(
            db,
            ActivityEventType.UserAccountEmailVerified,
            user.Id,
            operation: () => users.ConfirmEmailAsync(user, token),
            changes: [new(ActivityFieldNames.UserAccount.EmailConfirmed, "False", "True")]);
        if (!result.Succeeded) {
            securityEvents.Write(new(SecurityAction.EmailVerificationConfirmed, SecurityOutcome.Rejected));
            return false;
        }

        securityEvents.Write(new(SecurityAction.EmailVerificationConfirmed, SecurityOutcome.Succeeded, user.Id));
        return true;
    }
}
