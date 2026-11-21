using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace KanbanCore.Infrastructure.Services;

public sealed class PasswordRecoveryService : IPasswordRecoveryService
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly AppDbContext _db;
    private readonly IAuthenticationEmailSender _emailSender;
    private readonly ISecurityEventWriter _securityEvents;
    private readonly ILogger<PasswordRecoveryService> _logger;
    private readonly PasswordRecoveryQueue _queue;

    public PasswordRecoveryService(
        UserManager<ApplicationUser> users,
        AppDbContext db,
        IAuthenticationEmailSender emailSender,
        ISecurityEventWriter securityEvents,
        ILogger<PasswordRecoveryService> logger,
        PasswordRecoveryQueue queue)
    {
        _users = users;
        _db = db;
        _emailSender = emailSender;
        _securityEvents = securityEvents;
        _logger = logger;
        _queue = queue;
    }

    public Task RequestAsync(string email, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_queue.TryEnqueue(email))
            _logger.LogWarning("Password recovery queue is full; request was not queued.");
        _securityEvents.Write(new(SecurityAction.PasswordRecoveryRequested, SecurityOutcome.Succeeded));
        return Task.CompletedTask;
    }

    public async Task DeliverAsync(string email, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var user = await _users.FindByEmailAsync(email);
        if (user is null || !user.IsActive || !user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email))
            return;

        var token = await _users.GeneratePasswordResetTokenAsync(user);
        try {
            await _emailSender.SendPasswordRecoveryAsync(user.Email, user.Id, token, ct);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception) {
            _logger.LogWarning("Password recovery delivery failed.");
        }
    }

    public async Task ResetAsync(
        string userId,
        string token,
        string newPassword,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var user = await _users.FindByIdAsync(userId);
        if (user is null || !user.IsActive || !user.EmailConfirmed) {
            _securityEvents.Write(new(SecurityAction.PasswordResetRejected, SecurityOutcome.Rejected));
            throw new InvalidInputException("Unable to reset your password with the provided details.");
        }

        // Identity validates the token and password, and atomically updates the password and security stamp.
        var passwordChanged = user.PasswordHash is null ||
            _users.PasswordHasher.VerifyHashedPassword(user, user.PasswordHash, newPassword) == PasswordVerificationResult.Failed;
        IdentityResult result;
        if (passwordChanged) {
            result = await UserAccountActivity.ExecuteIdentityChangeAsync(
                _db,
                ActivityEventType.UserAccountPasswordChanged,
                user.Id,
                operation: () => _users.ResetPasswordAsync(user, token, newPassword));
        } else {
            result = await _users.ResetPasswordAsync(user, token, newPassword);
        }
        if (!result.Succeeded) {
            _securityEvents.Write(new(SecurityAction.PasswordResetRejected, SecurityOutcome.Rejected));
            throw new InvalidInputException("Unable to reset your password with the provided details.");
        }

        _securityEvents.Write(new(SecurityAction.PasswordChanged, SecurityOutcome.Succeeded, user.Id));
    }
}
