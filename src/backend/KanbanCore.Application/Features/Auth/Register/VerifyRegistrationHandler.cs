using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Application.Features.Auth.Register;

public sealed class VerifyRegistrationHandler(IRegistrationService registrationService)
{
    private const int OtpLength = 6;

    public Task<bool> HandleAsync(
        Guid registrationId,
        string sessionSecret,
        VerifyRegistrationRequest request,
        CancellationToken ct = default)
    {
        var otp = request.Otp;
        if (string.IsNullOrEmpty(otp) || otp.Length != OtpLength ||
            otp.Any(character => character is < '0' or > '9'))
            return Task.FromResult(false);

        return registrationService.VerifyAsync(registrationId, sessionSecret, otp, ct);
    }
}
