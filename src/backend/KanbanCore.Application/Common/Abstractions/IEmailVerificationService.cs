namespace KanbanCore.Application.Common.Abstractions;

public interface IEmailVerificationService
{
    Task RequestAsync(string userId, CancellationToken cancellationToken = default);
    Task<bool> ConfirmAsync(string userId, string token, CancellationToken cancellationToken = default);
}
