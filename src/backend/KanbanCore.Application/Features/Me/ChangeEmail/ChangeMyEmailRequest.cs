using System.ComponentModel.DataAnnotations;

namespace KanbanCore.Application.Features.Me.ChangeEmail;

public sealed record ChangeMyEmailRequest(
    [Required, StringLength(256)] string Email,
    [Required] string CurrentPassword,
    [Required] string ConcurrencyStamp);
