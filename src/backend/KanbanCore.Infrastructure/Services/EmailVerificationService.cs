using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace KanbanCore.Infrastructure.Services;

public sealed class EmailVerificationService : IEmailVerificationService
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly AppDbContext _db;
    private readonly IAuthenticationEmailSender _emailSender;
    private readonly ILogger<EmailVerificationService> _logger;
    private readonly ISecurityEventWriter _securityEvents;

    public EmailVerificationService(
        UserManager<ApplicationUser> users,
        AppDbContext db,
        IAuthenticationEmailSender emailSender,
        ILogger<EmailVerificationService> logger,
        ISecurityEventWriter securityEvents)
    {
        _users = users;
        _db = db;
        _emailSender = emailSender;
        _logger = logger;
        _securityEvents = securityEvents;
    }

    public async Task RequestAsync(string userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _securityEvents.Write(new(SecurityAction.EmailVerificationRequested, SecurityOutcome.Succeeded));

        var user = await _users.FindByIdAsync(userId);
        if (user is null || !user.IsActive || user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email))
            return;

        var token = await _users.GenerateEmailConfirmationTokenAsync(user);
        try {
            await _emailSender.SendEmailVerificationAsync(user.Email, user.Id, token, cancellationToken);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception) {
            _logger.LogWarning("Email verification delivery failed.");
        }
    }

    public async Task<bool> ConfirmAsync(string userId, string token, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await _users.FindByIdAsync(userId);
        if (user is null || !user.IsActive) {
            _securityEvents.Write(new(SecurityAction.EmailVerificationConfirmed, SecurityOutcome.Rejected));
            return false;
        }

        // Validate even for confirmed accounts, so arbitrary tokens never produce a success response.
        var tokenIsValid = await _users.VerifyUserTokenAsync(
            user,
            _users.Options.Tokens.EmailConfirmationTokenProvider,
            UserManager<ApplicationUser>.ConfirmEmailTokenPurpose,
            token);

        if (!tokenIsValid) {
            _securityEvents.Write(new(SecurityAction.EmailVerificationConfirmed, SecurityOutcome.Rejected));
            return false;
        }

        if (user.EmailConfirmed) {
            _securityEvents.Write(new(SecurityAction.EmailVerificationConfirmed, SecurityOutcome.NoChange, user.Id));
            return true;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = await UserAccountActivity.ExecuteIdentityChangeAsync(
            _db,
            ActivityEventType.UserAccountEmailVerified,
            user.Id,
            operation: () => _users.ConfirmEmailAsync(user, token),
            changes: [new(ActivityFieldNames.UserAccount.EmailConfirmed, "False", "True")]);
        if (!result.Succeeded) {
            _securityEvents.Write(new(SecurityAction.EmailVerificationConfirmed, SecurityOutcome.Rejected));
            return false;
        }

        _securityEvents.Write(new(SecurityAction.EmailVerificationConfirmed, SecurityOutcome.Succeeded, user.Id));
        return true;
    }
}
