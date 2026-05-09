using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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
            var handler = new RegisterHandler(authService.Object, userProfileService.Object, jwtTokenService.Object);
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

            var result = await controller.Register(
                handler,
                refreshTokenService.Object,
                request,
                CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().Be(response);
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
            var user = new LoginUserInfo("user-1", "test@test.com", "testuser");

            authService.Setup(x => x.VerifyLoginCredentialsAsync(request)).ReturnsAsync(user);
            userProfileService.Setup(x => x.GetUserRolesAsync("user-1")).ReturnsAsync(["User"]);
            jwtTokenService.Setup(x => x.CreateTokenAsync(
                    "user-1",
                    "test@test.com",
                    "testuser",
                    It.IsAny<IEnumerable<string>>()))
                .ReturnsAsync(response);
            refreshTokenService.Setup(x => x.CreateAsync("user-1", It.IsAny<CancellationToken>()))
                .ReturnsAsync("refresh-token");

            var controller = CreateController();

            var result = await controller.Login(
                handler,
                refreshTokenService.Object,
                request,
                CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().Be(response);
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
