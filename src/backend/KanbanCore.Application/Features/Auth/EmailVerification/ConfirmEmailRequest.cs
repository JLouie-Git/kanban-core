using System.ComponentModel.DataAnnotations;

namespace KanbanCore.Application.Features.Auth.EmailVerification;

public sealed record ConfirmEmailRequest([Required, StringLength(128)] string UserId,
    [Required, StringLength(4096)] string Token)
{
    public override string ToString() => $"{nameof(ConfirmEmailRequest)} {{ [REDACTED] }}";
}
