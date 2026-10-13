namespace KanbanCore.Application.Common.Abstractions;

public interface IAuthenticationEmailSender
{
    Task SendEmailVerificationAsync(
        string email,
        string userId,
        string token,
        CancellationToken cancellationToken = default);

    Task SendPasswordRecoveryAsync(
        string email,
        string userId,
        string token,
        CancellationToken cancellationToken = default);
}
