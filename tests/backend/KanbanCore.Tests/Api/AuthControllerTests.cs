using KanbanCore.Infrastructure.Options;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentAssertions;
using KanbanCore.Api.Auth;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;

namespace KanbanCore.Tests.Api
{
    public class AuthControllerTests
    {
        [Fact]
        public async Task Register_ShouldReturnOkAndSetRefreshCookie_WhenHandlerReturnsToken()
        {
            var authService = new Mock<IAuthService>();
            var userProfileService = new Mock<IUserProfileService>();
            var jwtTokenService = new Mock<IJwtTokenService>();
            var refreshTokenService = new Mock<IRefreshTokenService>();
            var handler = CreateRegisterHandler(
                authService.Object,
                userProfileService.Object,
                jwtTokenService.Object,
                refreshTokenService.Object);
            var request = new RegisterRequest("test@test.com", "testuser", "Password123!");
            var response = new AuthResponse(CreateToken("user-1"), DateTime.UtcNow.AddMinutes(15));

            authService.Setup(x => x.EmailExistAsync(request.Email)).ReturnsAsync(false);
            authService.Setup(x => x.UsernameExistAsync(request.Username)).ReturnsAsync(false);
            authService.Setup(x => x.CreateUserWithDefaultRoleAsync(request)).ReturnsAsync("user-1");
            userProfileService.Setup(x => x.GetUserRolesAsync("user-1")).ReturnsAsync(["User"]);
            jwtTokenService.Setup(x => x.CreateTokenAsync(
                    "user-1",
                    request.Email,
                    request.Username,
                    It.IsAny<IEnumerable<string>>()))
                .ReturnsAsync(response);
            refreshTokenService.Setup(x => x.CreateAsync("user-1", It.IsAny<CancellationToken>()))
                .ReturnsAsync("refresh-token");

            var controller = CreateController();
            controller.Request.Headers.Origin = "http://localhost:5173";

            var result = await controller.Register(
                handler,
                CreateOriginValidator(controller),
                CreateRefreshTokenCookie(controller),
                request,
                CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().Be(response);
            RefreshCookieAssertions.AssertOptions(controller.HttpContext);
        }

        [Fact]
        public async Task Register_ShouldNotSetRefreshCookie_WhenRefreshTokenCreationFails()
        {
            var authService = new Mock<IAuthService>();
            var userProfileService = new Mock<IUserProfileService>();
            var jwtTokenService = new Mock<IJwtTokenService>();
            var refreshTokenService = new Mock<IRefreshTokenService>();
            var handler = CreateRegisterHandler(
                authService.Object,
                userProfileService.Object,
                jwtTokenService.Object,
                refreshTokenService.Object);
            var request = new RegisterRequest("test@test.com", "testuser", "Password123!");
            var response = new AuthResponse(CreateToken("user-1"), DateTime.UtcNow.AddMinutes(15));

            authService.Setup(x => x.EmailExistAsync(request.Email)).ReturnsAsync(false);
            authService.Setup(x => x.UsernameExistAsync(request.Username)).ReturnsAsync(false);
            authService.Setup(x => x.CreateUserWithDefaultRoleAsync(request)).ReturnsAsync("user-1");
            userProfileService.Setup(x => x.GetUserRolesAsync("user-1")).ReturnsAsync(["User"]);
            jwtTokenService.Setup(x => x.CreateTokenAsync(
                    "user-1",
                    request.Email,
                    request.Username,
                    It.IsAny<IEnumerable<string>>()))
                .ReturnsAsync(response);
            refreshTokenService.Setup(x => x.CreateAsync("user-1", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Refresh token store failed."));

            var controller = CreateController();
            controller.Request.Headers.Origin = "http://localhost:5173";

            var act = async () => await controller.Register(
                handler,
                CreateOriginValidator(controller),
                CreateRefreshTokenCookie(controller),
                request,
                CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Refresh token store failed.");
            controller.Response.Headers.SetCookie.ToString().Should().BeEmpty();
        }

        [Fact]
        public async Task Login_ShouldReturnOkAndSetRefreshCookie_WhenHandlerReturnsToken()
        {
            var authService = new Mock<IAuthService>();
            var userProfileService = new Mock<IUserProfileService>();
            var jwtTokenService = new Mock<IJwtTokenService>();
            var refreshTokenService = new Mock<IRefreshTokenService>();
            var handler = new LoginHandler(authService.Object, userProfileService.Object, jwtTokenService.Object);
            var request = new LoginRequest("testuser", "Password123!");
            var response = new AuthResponse(CreateToken("user-1"), DateTime.UtcNow.AddMinutes(15));
            var user = new LoginUserInfo("user-1", "test@test.com", "testuser", "security-stamp");

            authService.Setup(x => x.VerifyLoginCredentialsAsync(request)).ReturnsAsync(user);
            userProfileService.Setup(x => x.GetUserRolesAsync("user-1")).ReturnsAsync(["User"]);
            jwtTokenService.Setup(x => x.CreateTokenAsync(
                    "user-1",
                    "test@test.com",
                    "testuser",
                    It.IsAny<IEnumerable<string>>(), "security-stamp"))
                .ReturnsAsync(response);
            refreshTokenService.Setup(x => x.CreateAsync(
                    "user-1",
                    "security-stamp",
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync("refresh-token");

            var controller = CreateController();
            controller.Request.Headers.Origin = "http://localhost:5173";

            var result = await controller.Login(
                handler,
                refreshTokenService.Object,
                CreateOriginValidator(controller),
                CreateCurrentUser(controller),
                CreateRefreshTokenCookie(controller),
                request,
                CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().Be(response with { SecurityStamp = "security-stamp" });
            RefreshCookieAssertions.AssertOptions(controller.HttpContext);
        }

        [Fact]
        public void LoginRegisterRefreshAndLogout_ShouldAllowAnonymous()
        {
            foreach (var methodName in new[]
            {
                nameof(AuthController.Login),
                nameof(AuthController.Register),
                nameof(AuthController.Refresh),
                nameof(AuthController.Logout)
            })
            {
                var attributes = typeof(AuthController)
                    .GetMethod(methodName)!
                    .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true);

                attributes.Should().NotBeEmpty();
            }
        }

        [Fact]
        public async Task Register_ShouldRejectDisallowedOrigin()
        {
            var authService = new Mock<IAuthService>();
            var userProfileService = new Mock<IUserProfileService>();
            var jwtTokenService = new Mock<IJwtTokenService>();
            var refreshTokenService = new Mock<IRefreshTokenService>();
            var handler = CreateRegisterHandler(
                authService.Object,
                userProfileService.Object,
                jwtTokenService.Object,
                refreshTokenService.Object);
            var request = new RegisterRequest("test@test.com", "testuser", "Password123!");
            var controller = CreateController();
            controller.Request.Headers.Origin = "https://evil.example";

            var result = await controller.Register(
                handler,
                CreateOriginValidator(controller),
                CreateRefreshTokenCookie(controller),
                request,
                CancellationToken.None);

            result.Result.Should().BeOfType<StatusCodeResult>()
                .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
            authService.Verify(
                x => x.CreateUserWithDefaultRoleAsync(It.IsAny<RegisterRequest>()),
                Times.Never);
            refreshTokenService.Verify(
                x => x.CreateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task Register_ShouldRejectMissingOrigin()
        {
            var authService = new Mock<IAuthService>();
            var userProfileService = new Mock<IUserProfileService>();
            var jwtTokenService = new Mock<IJwtTokenService>();
            var refreshTokenService = new Mock<IRefreshTokenService>();
            var handler = CreateRegisterHandler(
                authService.Object,
                userProfileService.Object,
                jwtTokenService.Object,
                refreshTokenService.Object);
            var request = new RegisterRequest("test@test.com", "testuser", "Password123!");
            var controller = CreateController();

            var result = await controller.Register(
                handler,
                CreateOriginValidator(controller),
                CreateRefreshTokenCookie(controller),
                request,
                CancellationToken.None);

            result.Result.Should().BeOfType<StatusCodeResult>()
                .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
            authService.Verify(
                x => x.CreateUserWithDefaultRoleAsync(It.IsAny<RegisterRequest>()),
                Times.Never);
            refreshTokenService.Verify(
                x => x.CreateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task Login_ShouldRejectDisallowedOrigin()
        {
            var authService = new Mock<IAuthService>();
            var userProfileService = new Mock<IUserProfileService>();
            var jwtTokenService = new Mock<IJwtTokenService>();
            var refreshTokenService = new Mock<IRefreshTokenService>();
            var handler = new LoginHandler(authService.Object, userProfileService.Object, jwtTokenService.Object);
            var request = new LoginRequest("testuser", "Password123!");
            var controller = CreateController();
            controller.Request.Headers.Origin = "https://evil.example";

            var result = await controller.Login(
                handler,
                refreshTokenService.Object,
                CreateOriginValidator(controller),
                CreateCurrentUser(controller),
                CreateRefreshTokenCookie(controller),
                request,
                CancellationToken.None);

            result.Result.Should().BeOfType<StatusCodeResult>()
                .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
            authService.Verify(
                x => x.VerifyLoginCredentialsAsync(It.IsAny<LoginRequest>()),
                Times.Never);
            refreshTokenService.Verify(
                x => x.CreateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task Login_ShouldRejectMissingOrigin()
        {
            var authService = new Mock<IAuthService>();
            var userProfileService = new Mock<IUserProfileService>();
            var jwtTokenService = new Mock<IJwtTokenService>();
            var refreshTokenService = new Mock<IRefreshTokenService>();
            var handler = new LoginHandler(authService.Object, userProfileService.Object, jwtTokenService.Object);
            var request = new LoginRequest("testuser", "Password123!");
            var controller = CreateController();

            var result = await controller.Login(
                handler,
                refreshTokenService.Object,
                CreateOriginValidator(controller),
                CreateCurrentUser(controller),
                CreateRefreshTokenCookie(controller),
                request,
                CancellationToken.None);

            result.Result.Should().BeOfType<StatusCodeResult>()
                .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
            authService.Verify(
                x => x.VerifyLoginCredentialsAsync(It.IsAny<LoginRequest>()),
                Times.Never);
            refreshTokenService.Verify(
                x => x.CreateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task Refresh_ShouldRejectDisallowedOrigin()
        {
            var refreshTokenService = new Mock<IRefreshTokenService>();
            var controller = CreateController();
            controller.Request.Headers.Origin = "https://evil.example";
            controller.Request.Headers.Cookie = "kanban_core_refresh_token=refresh-token";

            var result = await controller.Refresh(
                refreshTokenService.Object,
                CreateOriginValidator(controller),
                CreateRefreshTokenCookie(controller),
                CancellationToken.None);

            result.Result.Should().BeOfType<StatusCodeResult>()
                .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
            refreshTokenService.Verify(
                x => x.RotateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task Refresh_ShouldAllowConfiguredOrigin()
        {
            var refreshTokenService = new Mock<IRefreshTokenService>();
            var response = new AuthResponse(
                CreateToken("user-1"),
                DateTime.UtcNow.AddMinutes(5),
                "new-refresh-token");
            refreshTokenService.Setup(x => x.RotateAsync("refresh-token", It.IsAny<CancellationToken>()))
                .ReturnsAsync(response);

            var controller = CreateController();
            controller.Request.Headers.Origin = "http://localhost:5173";
            controller.Request.Headers.Cookie = "kanban_core_refresh_token=refresh-token";

            var result = await controller.Refresh(
                refreshTokenService.Object,
                CreateOriginValidator(controller),
                CreateRefreshTokenCookie(controller),
                CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().Be(response);
            RefreshCookieAssertions.AssertOptions(controller.HttpContext, "new-refresh-token");
        }

        [Fact]
        public async Task Logout_ShouldRejectDisallowedOrigin()
        {
            var refreshTokenService = new Mock<IRefreshTokenService>();
            var controller = CreateController();
            controller.Request.Headers.Origin = "https://evil.example";
            controller.Request.Headers.Cookie = "kanban_core_refresh_token=refresh-token";

            var result = await controller.Logout(
                refreshTokenService.Object,
                CreateOriginValidator(controller),
                CreateRefreshTokenCookie(controller),
                CancellationToken.None);

            result.Should().BeOfType<StatusCodeResult>()
                .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
            refreshTokenService.Verify(
                x => x.RevokeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task Logout_ShouldClearCookieAndReturnNoContent_WhenRefreshTokenIsAlreadyInvalid()
        {
            var refreshTokenService = new Mock<IRefreshTokenService>();
            refreshTokenService
                .Setup(x => x.RevokeAsync("refresh-token", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new UnauthorizedAccessException("Invalid refresh token."));

            var controller = CreateController();
            controller.Request.Headers.Origin = "http://localhost:5173";
            controller.Request.Headers.Cookie = "kanban_core_refresh_token=refresh-token";

            var result = await controller.Logout(
                refreshTokenService.Object,
                CreateOriginValidator(controller),
                CreateRefreshTokenCookie(controller),
                CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            controller.Response.Headers.SetCookie.ToString()
                .Should().Contain("kanban_core_refresh_token=");
            controller.Response.Headers.SetCookie.ToString()
                .Should().Contain("expires=Thu, 01 Jan 1970");
            RefreshCookieAssertions.AssertOptions(controller.HttpContext, string.Empty);
        }

        [Fact]
        public async Task Refresh_ShouldRejectMissingOrigin_WhenRefreshCookieIsPresent()
        {
            var refreshTokenService = new Mock<IRefreshTokenService>();
            var controller = CreateController();
            controller.Request.Headers.Cookie = "kanban_core_refresh_token=refresh-token";

            var result = await controller.Refresh(
                refreshTokenService.Object,
                CreateOriginValidator(controller),
                CreateRefreshTokenCookie(controller),
                CancellationToken.None);

            result.Result.Should().BeOfType<StatusCodeResult>()
                .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
            refreshTokenService.Verify(
                x => x.RotateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        private static AuthController CreateController()
        {
            return new AuthController
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext()
                }
            };
        }

        private static CurrentUser CreateCurrentUser(AuthController controller)
        {
            return new CurrentUser(new HttpContextAccessor
            {
                HttpContext = controller.HttpContext
            });
        }

        private static RefreshTokenCookie CreateRefreshTokenCookie(AuthController controller)
        {
            return new RefreshTokenCookie(new HttpContextAccessor
            {
                HttpContext = controller.HttpContext
            }, Options.Create(new RefreshTokenOptions()));
        }

        private static RegisterHandler CreateRegisterHandler(
            IAuthService authService,
            IUserProfileService userProfileService,
            IJwtTokenService jwtTokenService,
            IRefreshTokenService refreshTokenService)
        {
            return new RegisterHandler(
                authService,
                userProfileService,
                jwtTokenService,
                CreateAuthTransaction(),
                refreshTokenService);
        }

        private static IAuthTransaction CreateAuthTransaction()
        {
            var transaction = new Mock<IAuthTransaction>();
            transaction
                .Setup(x => x.ExecuteAsync(
                    It.IsAny<Func<CancellationToken, Task<RegisterSessionResult>>>(),
                    It.IsAny<Func<CancellationToken, Task<bool>>>(),
                    It.IsAny<CancellationToken>()))
                .Returns((Func<CancellationToken, Task<RegisterSessionResult>> operation, Func<CancellationToken, Task<bool>> _, CancellationToken ct) =>
                    operation(ct));

            return transaction.Object;
        }

        private static CookieAuthOriginValidator CreateOriginValidator(AuthController controller)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Cors:AllowedOrigins:0"] = "http://localhost:5173"
                })
                .Build();

            return new CookieAuthOriginValidator(
                configuration,
                new HttpContextAccessor
                {
                    HttpContext = controller.HttpContext
                });
        }

        private static string CreateToken(string userId)
        {
            var token = new JwtSecurityToken(claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId),
                new Claim(ClaimTypes.NameIdentifier, userId)
            ]);

            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }
}
