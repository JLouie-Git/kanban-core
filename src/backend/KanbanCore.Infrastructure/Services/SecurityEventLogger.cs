using KanbanCore.Application.Common.Abstractions;
using Microsoft.Extensions.Logging;

namespace KanbanCore.Infrastructure.Services;

public sealed class SecurityEventLogger(ILoggerFactory loggerFactory) : ISecurityEventWriter
{
    public const string CategoryName = "KanbanCore.Security";
    private readonly ILogger _logger = loggerFactory.CreateLogger(CategoryName);

    public void Write(SecurityEvent securityEvent)
    {
        var level = securityEvent.Action is SecurityAction.AuthenticationFailed
            or SecurityAction.AccountLockedOut or SecurityAction.RefreshTokenReplayDetected
            ? LogLevel.Warning : LogLevel.Information;

        _logger.Log(level, new EventId((int)securityEvent.Action, securityEvent.Action.ToString()),
            "Security event {SecurityAction} {Outcome}: UserId={UserId} ActorUserId={ActorUserId} ResourceId={ResourceId} FailedAttemptCount={FailedAttemptCount} LockoutEnd={LockoutEnd}",
            securityEvent.Action.ToString(), 
            securityEvent.Outcome.ToString(),
            securityEvent.UserId, 
            securityEvent.ActorUserId, 
            securityEvent.ResourceId,
            securityEvent.FailedAttemptCount, 
            securityEvent.LockoutEnd);
    }
}
