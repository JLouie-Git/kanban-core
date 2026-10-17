using KanbanCore.Application.Features.Auth.Register;

namespace KanbanCore.Application.Common.Abstractions;

public interface IRegistrationService
{
    Task<RegistrationStartResult> StartAsync(string email, CancellationToken ct = default);
    Task<bool> VerifyAsync(Guid registrationId, string secret, string otp, CancellationToken ct = default);
    Task<RegistrationStatus?> ResendAsync(Guid registrationId, string secret, CancellationToken ct = default);
    Task CompleteAsync(Guid registrationId, string secret, CompleteRegistrationRequest request, CancellationToken ct = default);
}
