namespace KanbanCore.Application.Common.Abstractions;

// Only internal identifiers and bounded event metadata belong here.
// Never pass requests, credentials, token hashes, security stamps, headers, or exceptions.
public interface ISecurityEventWriter
{
    // Provider failures must not interrupt the security operation being recorded.
    void Write(SecurityEvent securityEvent);
}

public sealed record SecurityEvent(
    SecurityAction Action,
    SecurityOutcome Outcome,
    string? UserId = null,
    string? ActorUserId = null,
    Guid? ResourceId = null,
    int? FailedAttemptCount = null,
    DateTimeOffset? LockoutEnd = null);

public enum SecurityAction
{
    AuthenticationFailed = 1000,
    AccountLockedOut = 1001,
    RefreshTokenReplayDetected = 1002,
    PasswordChanged = 1003,
    AccountDeactivated = 1004,
    AccountReactivated = 1005,
    AdminProjectReactivated = 1006,
    AdminProjectOwnershipTransferred = 1007,
    ProjectOwnershipTransferred = 1008,
    EmailVerificationRequested = 1009,
    EmailVerificationConfirmed = 1010,
    PasswordRecoveryRequested = 1011,
    PasswordResetRejected = 1012
}

public enum SecurityOutcome
{
    Succeeded,
    Rejected,
    Detected,
    NoChange
}
