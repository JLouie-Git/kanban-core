using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Application.Features.Auth.EmailVerification;

public sealed class ConfirmEmailHandler(ICurrentUser currentUser, IEmailVerificationService service)
{
    public Task<bool> HandleAsync(ConfirmEmailRequest request, CancellationToken ct)
    {
        if (!string.Equals(request.UserId, currentUser.UserId, StringComparison.Ordinal))
            return Task.FromResult(false);

        return service.ConfirmAsync(currentUser.UserId, request.Token, ct);
    }
}
