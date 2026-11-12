using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Validations;

namespace KanbanCore.Application.Features.Auth.Register;

public sealed class StartRegistrationHandler
{
    private const int MaximumEmailLength = 254;

    private readonly IRegistrationService _registrationService;

    public StartRegistrationHandler(IRegistrationService registrationService)
    {
        _registrationService = registrationService;
    }

    public Task<RegistrationStartResult> HandleAsync(StartRegistrationRequest request, CancellationToken ct = default)
    {
        var email = (request.Email ?? string.Empty).Trim();
        if (email.Length > MaximumEmailLength || !ValidationHelper.IsValidEmail(email))
            throw new InvalidInputException("Invalid email address.");

        return _registrationService.StartAsync(email, ct);
    }
}
