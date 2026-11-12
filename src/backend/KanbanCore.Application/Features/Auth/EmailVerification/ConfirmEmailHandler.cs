using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Application.Features.Auth.EmailVerification;

public sealed class ConfirmEmailHandler
{
    private readonly ICurrentUser _currentUser;
    private readonly IEmailVerificationService _service;
    private readonly ISecurityEventWriter _securityEvents;

    public ConfirmEmailHandler(
        ICurrentUser currentUser,
        IEmailVerificationService service,
        ISecurityEventWriter securityEvents)
    {
        _currentUser = currentUser;
        _service = service;
        _securityEvents = securityEvents;
    }

    public Task<bool> HandleAsync(ConfirmEmailRequest request, CancellationToken ct)
    {
        if (!string.Equals(request.UserId, _currentUser.UserId, StringComparison.Ordinal))
        {
            _securityEvents.Write(new SecurityEvent(
                Action: SecurityAction.EmailVerificationConfirmed,
                Outcome: SecurityOutcome.Rejected));
            return Task.FromResult(false);
        }

        return _service.ConfirmAsync(_currentUser.UserId, request.Token, ct);
    }
}
