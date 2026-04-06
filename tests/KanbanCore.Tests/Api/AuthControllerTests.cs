using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace KanbanCore.Tests.Api
{
    public class AuthControllerTests
    {
        [Fact]
        public async Task Register_ShouldReturnOk_WhenHandlerReturnsToken()
        {
            var authService = new Mock<IAuthService>();
            var userProfileService = new Mock<IUserProfileService>();
            var jwtTokenService = new Mock<IJwtTokenService>();
            var handler = new RegisterHandler(authService.Object, userProfileService.Object, jwtTokenService.Object);
            var request = new RegisterRequest("test@test.com", "testuser", "Password123!");
            var response = new AuthResponse("jwt-token", DateTime.UtcNow.AddHours(2));

            authService.Setup(x => x.EmailExistAsync(request.Email)).ReturnsAsync(false);
            authService.Setup(x => x.UsernameExistAsync(request.Username)).ReturnsAsync(false);
            authService.Setup(x => x.CreateUserWithDefaultRoleAsync(request)).ReturnsAsync("user-1");
            userProfileService.Setup(x => x.GetUserRolesAsync("user-1")).ReturnsAsync(["User"]);
            jwtTokenService.Setup(x => x.CreateTokenAsync("user-1", request.Email, request.Username, It.IsAny<IEnumerable<string>>()))
                .ReturnsAsync(response);

            var controller = new AuthController();

            var result = await controller.Register(handler, request);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().Be(response);
        }

        [Fact]
        public async Task Login_ShouldReturnOk_WhenHandlerReturnsToken()
        {
            var authService = new Mock<IAuthService>();
            var userProfileService = new Mock<IUserProfileService>();
            var jwtTokenService = new Mock<IJwtTokenService>();
            var handler = new LoginHandler(authService.Object, userProfileService.Object, jwtTokenService.Object);
            var request = new LoginRequest("testuser", "Password123!");
            var response = new AuthResponse("jwt-token", DateTime.UtcNow.AddHours(2));
            var user = new LoginUserInfo("user-1", "test@test.com", "testuser");

            authService.Setup(x => x.VerifyLoginCredentialsAsync(request)).ReturnsAsync(user);
            userProfileService.Setup(x => x.GetUserRolesAsync("user-1")).ReturnsAsync(["User"]);
            jwtTokenService.Setup(x => x.CreateTokenAsync("user-1", "test@test.com", "testuser", It.IsAny<IEnumerable<string>>()))
                .ReturnsAsync(response);

            var controller = new AuthController();

            var result = await controller.Login(handler, request);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().Be(response);
        }

        [Fact]
        public void Controller_ShouldAllowAnonymous()
        {
            var attributes = typeof(AuthController).GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true);

            attributes.Should().NotBeEmpty();
        }
    }
}
