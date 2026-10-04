using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace KanbanCore.Infrastructure.Services;

public sealed class EmailVerificationService(UserManager<ApplicationUser> users,
    IAuthenticationEmailSender emailSender, ILogger<EmailVerificationService> logger) : IEmailVerificationService
{
    public async Task RequestAsync(string userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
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
        if (user is null || !user.IsActive)
            return false;

        // Validate even for confirmed accounts, so arbitrary tokens never produce a success response.
        if (!await users.VerifyUserTokenAsync(user, users.Options.Tokens.EmailConfirmationTokenProvider,
                UserManager<ApplicationUser>.ConfirmEmailTokenPurpose, token))
            return false;

        if (user.EmailConfirmed)
            return true;

        cancellationToken.ThrowIfCancellationRequested();
        return (await users.ConfirmEmailAsync(user, token)).Succeeded;
    }
}
