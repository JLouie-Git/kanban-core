using System.ComponentModel.DataAnnotations;

namespace KanbanCore.Application.Features.Auth.Register;

public sealed record StartRegistrationRequest([Required] string Email);
public sealed record VerifyRegistrationRequest([Required] string Otp)
{
    public override string ToString() => "VerifyRegistrationRequest { [REDACTED] }";
}
public sealed record CompleteRegistrationRequest([Required] string Username, [Required] string Password)
{
    public override string ToString() => "CompleteRegistrationRequest { [REDACTED] }";
}
public sealed record RegistrationStatus(Guid RegistrationId, DateTimeOffset OtpExpiresAt, DateTimeOffset ExpiresAt);

// Internal service result. Only Status is returned in the response body.
public sealed record RegistrationStartResult(RegistrationStatus Status, string SessionSecret)
{
    public override string ToString() => "RegistrationStartResult { [REDACTED] }";
}
