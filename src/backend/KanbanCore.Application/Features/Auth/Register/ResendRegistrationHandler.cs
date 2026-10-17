using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Application.Features.Auth.Register;

public sealed class ResendRegistrationHandler(IRegistrationService registrationService)
{
    public Task<RegistrationStatus?> HandleAsync(Guid registrationId, string sessionSecret, CancellationToken ct = default)
    {
        return registrationService.ResendAsync(registrationId, sessionSecret, ct);
    }
}
