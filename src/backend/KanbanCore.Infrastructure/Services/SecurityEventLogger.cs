using KanbanCore.Application.Common.Abstractions;
using Microsoft.Extensions.Logging;

namespace KanbanCore.Infrastructure.Services;

public sealed class SecurityEventLogger(ILoggerFactory loggerFactory) : ISecurityEventWriter
{
    public const string CategoryName = "KanbanCore.Security";

    public void Write(SecurityEvent securityEvent)
    {
        var level = securityEvent.Action is SecurityAction.AuthenticationFailed
            or SecurityAction.AccountLockedOut or SecurityAction.RefreshTokenReplayDetected
            ? LogLevel.Warning : LogLevel.Information;

        try
        {
            loggerFactory.CreateLogger(CategoryName).Log(level, new EventId((int)securityEvent.Action, securityEvent.Action.ToString()),
                "Security event {SecurityAction} {Outcome}: UserId={UserId} ActorUserId={ActorUserId} ResourceId={ResourceId} FailedAttemptCount={FailedAttemptCount} LockoutEnd={LockoutEnd}",
                securityEvent.Action.ToString(),
                securityEvent.Outcome.ToString(),
                securityEvent.UserId,
                securityEvent.ActorUserId,
                securityEvent.ResourceId,
                securityEvent.FailedAttemptCount,
                securityEvent.LockoutEnd);
        }
        catch (Exception)
        {
            // Operational logging must not prevent lockout persistence, replay
            // revocation, or completion of an already committed change.
            // Don't log the provider exception: it may contain secrets or recurse.
        }
    }
}
