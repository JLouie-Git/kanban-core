using FluentAssertions;
using KanbanCore.Api.Auth;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Infrastructure.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;

namespace KanbanCore.Tests.Api;

public sealed class RegistrationControllerTests
{
    [Fact]
    public async Task Start_ReturnsOnlyPublicStatus_AndSetsSecureAttemptCookie_WithProxyPath()
    {
        var controller = Controller("https://localhost");
        controller.Request.PathBase = "/kanban";
        var service = new Mock<IRegistrationService>();
        var status = new RegistrationStatus(Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(3), DateTimeOffset.UtcNow.AddMinutes(9));
        service.Setup(x => x.StartAsync("new@example.test", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegistrationStartResult(status, "session-secret"));
        var result = await controller.Register(new StartRegistrationHandler(service.Object), Origin(controller), Cookie(controller), new("new@example.test"), default);
        result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().Be(status);
        var header = controller.Response.Headers.SetCookie.ToString();
        header.Should().Contain(RegistrationCookie.Name(status.RegistrationId) + "=session-secret")
            .And.Contain("path=/kanban/api/auth/register").And.Contain("secure").And.Contain("httponly").And.Contain("samesite=none");
        header.Should().NotContain(RefreshTokenCookie.Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://foreign.example.test")]
    [InlineData("null")]
    public async Task EveryOperation_RequiresTrustedOrigin(string? origin)
    {
        var controller = Controller(origin);
        var service = new Mock<IRegistrationService>(MockBehavior.Strict);
        var validator = Origin(controller);
        var cookie = Cookie(controller);
        var start = await controller.Register(new StartRegistrationHandler(service.Object), validator, cookie, new("new@example.test"), default);
        start.Result.Should().BeOfType<StatusCodeResult>().Which.StatusCode.Should().Be(403);
        (await controller.VerifyRegistration(Guid.NewGuid(), new VerifyRegistrationHandler(service.Object), validator, cookie, new("123456"), default))
            .Should().BeOfType<StatusCodeResult>().Which.StatusCode.Should().Be(403);
        (await controller.ResendRegistration(Guid.NewGuid(), new ResendRegistrationHandler(service.Object), validator, cookie, default)).Result
            .Should().BeOfType<StatusCodeResult>().Which.StatusCode.Should().Be(403);
        (await controller.CompleteRegistration(Guid.NewGuid(), new CompleteRegistrationHandler(service.Object), validator, cookie, new("user", "Password123!"), default))
            .Should().BeOfType<StatusCodeResult>().Which.StatusCode.Should().Be(403);
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public void SensitiveRegistrationContracts_RedactCredentials()
    {
        new VerifyRegistrationRequest("123456").ToString().Should().NotContain("123456");
        new CompleteRegistrationRequest("username", "Password123!").ToString().Should().NotContain("Password123!");
        new RegistrationStartResult(new(Guid.NewGuid(), default, default), "secret").ToString().Should().NotContain("secret");
    }

    private static AuthController Controller(string? origin)
    {
        var controller = new AuthController { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        controller.Request.Scheme = "https";
        controller.Request.Host = new HostString("localhost");
        if (origin is not null) controller.Request.Headers.Origin = origin;
        return controller;
    }
    private static CookieAuthOriginValidator Origin(AuthController controller) =>
        new(new ConfigurationBuilder().Build(), new HttpContextAccessor { HttpContext = controller.HttpContext });
    private static RegistrationCookie Cookie(AuthController controller) =>
        new(new HttpContextAccessor { HttpContext = controller.HttpContext }, Options.Create(new RegistrationOptions()), TimeProvider.System);
}
