using KanbanCore.Application.Common.Abstractions;
using Microsoft.Extensions.Logging;

namespace KanbanCore.Infrastructure.Services;

public sealed class SecurityEventLogger : ISecurityEventWriter
{
    public const string CategoryName = "KanbanCore.Security";

    private readonly ILoggerFactory _loggerFactory;

    public SecurityEventLogger(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
    }

    public void Write(SecurityEvent securityEvent)
    {
        var level = securityEvent.Action is SecurityAction.AuthenticationFailed
            or SecurityAction.AccountLockedOut or SecurityAction.RefreshTokenReplayDetected
            ? LogLevel.Warning : LogLevel.Information;

        try {
            var logger = _loggerFactory.CreateLogger(CategoryName);
            var eventId = new EventId((int)securityEvent.Action, securityEvent.Action.ToString());
            if (securityEvent.Action == SecurityAction.AccountLockedOut) {
                logger.Log(level, eventId,
                    "Security event {SecurityAction} {Outcome}: UserId={UserId} ActorUserId={ActorUserId} ResourceId={ResourceId} FailedAttemptCount={FailedAttemptCount} LockoutEnd={LockoutEnd}",
                    securityEvent.Action.ToString(),
                    securityEvent.Outcome.ToString(),
                    securityEvent.UserId,
                    securityEvent.ActorUserId,
                    securityEvent.ResourceId,
                    securityEvent.FailedAttemptCount,
                    securityEvent.LockoutEnd);
            } else {
                logger.Log(level, eventId,
                    "Security event {SecurityAction} {Outcome}: UserId={UserId} ActorUserId={ActorUserId} ResourceId={ResourceId}",
                    securityEvent.Action.ToString(),
                    securityEvent.Outcome.ToString(),
                    securityEvent.UserId,
                    securityEvent.ActorUserId,
                    securityEvent.ResourceId);
            }
        } catch (Exception) {
            // Operational logging must not prevent lockout persistence, replay
            // revocation, or completion of an already committed change.
            // Don't log the provider exception: it may contain secrets or recurse.
        }
    }
}
