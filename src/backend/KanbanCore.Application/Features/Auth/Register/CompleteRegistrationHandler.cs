using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Validations;

namespace KanbanCore.Application.Features.Auth.Register;

public sealed class CompleteRegistrationHandler
{
    private readonly IRegistrationService _registrationService;

    public CompleteRegistrationHandler(IRegistrationService registrationService)
    {
        _registrationService = registrationService;
    }

    public Task HandleAsync(
        Guid registrationId,
        string sessionSecret,
        CompleteRegistrationRequest request,
        CancellationToken ct = default)
    {
        var username = (request.Username ?? string.Empty).Trim();
        if (!ValidationHelper.IsValidUsername(username))
            throw new InvalidInputException("Invalid username.");

        if (string.IsNullOrWhiteSpace(request.Password))
            throw new InvalidInputException("Password is required.");

        var cleanedRequest = new CompleteRegistrationRequest(username, request.Password);
        return _registrationService.CompleteAsync(registrationId, sessionSecret, cleanedRequest, ct);
    }
}
