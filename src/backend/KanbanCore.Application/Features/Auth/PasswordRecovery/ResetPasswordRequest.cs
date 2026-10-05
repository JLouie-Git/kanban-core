using System.ComponentModel.DataAnnotations;

namespace KanbanCore.Application.Features.Auth.PasswordRecovery;

public sealed record ResetPasswordRequest(
    [Required, StringLength(128)] string UserId,
    [Required, StringLength(4096)] string Token,
    [Required, StringLength(128)] string NewPassword)
{
    public override string ToString() => $"{nameof(ResetPasswordRequest)} {{ [REDACTED] }}";
}
