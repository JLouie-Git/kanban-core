namespace KanbanCore.Application.Common.Abstractions;

public interface IPasswordRecoveryService
{
    Task RequestAsync(string email, CancellationToken ct = default);
    Task ResetAsync(
        string userId,
        string token,
        string newPassword,
        CancellationToken ct = default);
}
