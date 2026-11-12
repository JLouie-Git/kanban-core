using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Application.Features.Auth.Register;

public sealed class ResendRegistrationHandler
{
    private readonly IRegistrationService _registrationService;

    public ResendRegistrationHandler(IRegistrationService registrationService)
    {
        _registrationService = registrationService;
    }

    public Task<RegistrationStatus> HandleAsync(Guid registrationId, string sessionSecret, CancellationToken ct = default)
    {
        return _registrationService.ResendAsync(registrationId, sessionSecret, ct);
    }
}
