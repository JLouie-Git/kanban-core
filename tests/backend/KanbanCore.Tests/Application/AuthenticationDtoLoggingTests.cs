using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.EmailVerification;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.PasswordRecovery;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Application.Features.Me.ChangeEmail;
using KanbanCore.Application.Features.Me.ChangePassword;

namespace KanbanCore.Tests.Application;

public sealed class AuthenticationDtoLoggingTests
{
    private const string Secret = "synthetic-private-value";

    public static IEnumerable<object[]> SensitiveDtos()
    {
        yield return [new RegisterRequest("member@example.test", "member", Secret)];
        yield return [new LoginRequest("member", Secret)];
        yield return [new ConfirmEmailRequest("user-id", Secret)];
        yield return [new ResetPasswordRequest("user-id", Secret, Secret)];
        yield return [new ChangeMyPasswordRequest(Secret, Secret)];
        yield return [new ChangeMyEmailRequest("member@example.test", Secret, Secret)];
        yield return [new AuthResponse(Secret, DateTime.UnixEpoch, Secret, Secret)];
    }

    [Theory]
    [MemberData(nameof(SensitiveDtos))]
    public void DiagnosticStrings_ExcludeSecrets_WithoutChangingApiSerialization(object dto)
    {
        dto.ToString().Should().NotContain(Secret);
        JsonSerializer.Serialize(dto, dto.GetType()).Should().Contain(Secret);
    }
}
