using System.ComponentModel.DataAnnotations;

namespace KanbanCore.Application.Features.Auth.PasswordRecovery;

public sealed record ForgotPasswordRequest([Required, EmailAddress, StringLength(256)] string Email);
