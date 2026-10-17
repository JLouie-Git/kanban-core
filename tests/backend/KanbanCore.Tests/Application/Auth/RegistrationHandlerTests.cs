using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Register;
using Moq;

namespace KanbanCore.Tests.Application.Auth;

public sealed class RegistrationHandlerTests
{
    [Fact]
    public async Task Start_TrimsEmailWithoutChangingCase_AndPassesCancellation()
    {
        var service = new Mock<IRegistrationService>(MockBehavior.Strict);
        using var cancellation = new CancellationTokenSource();
        var expected = new RegistrationStartResult(new(Guid.NewGuid(), default, default), "session-secret");
        service.Setup(registrationService => registrationService.StartAsync("Owner@example.test", cancellation.Token))
            .ReturnsAsync(expected);
        var handler = new StartRegistrationHandler(service.Object);

        var result = await handler.HandleAsync(new("  Owner@example.test  "), cancellation.Token);

        result.Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("invalid")]
    [InlineData("Owner <owner@example.test>")]
    public async Task Start_RejectsInvalidEmailBeforeStartingAnAttempt(string email)
    {
        var service = new Mock<IRegistrationService>(MockBehavior.Strict);
        var handler = new StartRegistrationHandler(service.Object);

        var start = () => handler.HandleAsync(new(email));

        await start.Should().ThrowAsync<InvalidInputException>().WithMessage("Invalid email address.");
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Start_RejectsEmailExceedingTheStorageLimit()
    {
        var service = new Mock<IRegistrationService>(MockBehavior.Strict);
        var handler = new StartRegistrationHandler(service.Object);
        var email = new string('a', 243) + "@example.test";

        var start = () => handler.HandleAsync(new(email));

        await start.Should().ThrowAsync<InvalidInputException>();
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Complete_TrimsUsername_PreservesPasswordAndSessionCredentials()
    {
        var service = new Mock<IRegistrationService>(MockBehavior.Strict);
        var registrationId = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var expected = new CompleteRegistrationRequest("Owner", " Password123! ");
        service.Setup(registrationService => registrationService.CompleteAsync(
            registrationId, "session-secret", expected, cancellation.Token)).Returns(Task.CompletedTask);
        var handler = new CompleteRegistrationHandler(service.Object);

        await handler.HandleAsync(registrationId, "session-secret", new("  Owner  ", expected.Password), cancellation.Token);

        service.VerifyAll();
    }

    [Theory]
    [InlineData("", "Password123!")]
    [InlineData("ab", "Password123!")]
    [InlineData("invalid user", "Password123!")]
    [InlineData("owner", "")]
    [InlineData("owner", "  ")]
    public async Task Complete_RejectsInvalidDetailsBeforeAccountCreation(string username, string password)
    {
        var service = new Mock<IRegistrationService>(MockBehavior.Strict);
        var handler = new CompleteRegistrationHandler(service.Object);

        var complete = () => handler.HandleAsync(Guid.NewGuid(), "session-secret", new(username, password));

        await complete.Should().ThrowAsync<InvalidInputException>();
        service.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12345a")]
    [InlineData("123456 ")]
    [InlineData("１２３４５６")]
    public async Task Verify_RejectsMalformedCodesWithoutConsumingAnAttempt(string otp)
    {
        var service = new Mock<IRegistrationService>(MockBehavior.Strict);
        var handler = new VerifyRegistrationHandler(service.Object);

        var verified = await handler.HandleAsync(Guid.NewGuid(), "session-secret", new(otp));

        verified.Should().BeFalse();
        service.VerifyNoOtherCalls();
    }
}
