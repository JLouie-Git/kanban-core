using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Login;
using Moq;

namespace KanbanCore.Tests.Application.Auth
{
    public class LoginHandlerTests
    {
        private readonly Mock<IAuthService> _authService;
        private readonly Mock<IUserProfileService> _userProfileService;
        private readonly Mock<IJwtTokenService> _jwt;
        private readonly LoginHandler _handler;

        public LoginHandlerTests()
        {
            _authService = new Mock<IAuthService>();
            _userProfileService = new Mock<IUserProfileService>();
            _jwt = new Mock<IJwtTokenService>();

            _handler = new LoginHandler(
                _authService.Object, 
                _userProfileService.Object, 
                _jwt.Object
            );
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HandleAsync_ShouldThrow_WhenIdentifierIsNullOrWhitespace(string identifier)
        {
            var request = new LoginRequest(identifier, "Password123!");

            Func<Task> act = () => _handler.HandleAsync(request);

            await act.Should().ThrowAsync<InvalidInputException>()
                .WithMessage("*Invalid email/username*");

            _authService.Verify(
                x => x.VerifyLoginCredentialsAsync(
                    It.IsAny<LoginRequest>()), 
                Times.Never);

            _userProfileService.Verify(
                x => x.GetUserRolesAsync(
                    It.IsAny<string>()), 
                Times.Never);

            _jwt.Verify(
                x => x.CreateTokenAsync(
                    It.IsAny<string>(), 
                    It.IsAny<string>(), 
                    It.IsAny<string>(), 
                    It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>()),
                Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldTrimIdentifier_BeforeVerifyingCredentials()
        {
            var loginUserInfo = new LoginUserInfo(
                "user-id",
                "test@user.com",
                "testuser",
                "security-stamp");
            var roles = new List<string> { "User" };

            var request = new LoginRequest("  testuser  ", "Password123!");
            var response = new AuthResponse("fake-token", DateTime.UtcNow);

            _authService.Setup(x => x.VerifyLoginCredentialsAsync(It.IsAny<LoginRequest>()))
                .ReturnsAsync(loginUserInfo);

            _userProfileService.Setup(x => x.GetUserRolesAsync(loginUserInfo.Id))
                .ReturnsAsync(roles);

            _jwt.Setup(
                x => x.CreateTokenAsync(
                    It.IsAny<string>(), 
                    It.IsAny<string>(), 
                    It.IsAny<string>(), 
                    It.IsAny<List<string>>(), It.IsAny<string>()))
                .ReturnsAsync(response);

            var result = await _handler.HandleAsync(request);

            result.Should().Be(response with { SecurityStamp = "security-stamp" });

            _authService.Verify(x => x.VerifyLoginCredentialsAsync(
                It.Is<LoginRequest>(x => 
                    x.Identifier == request.Identifier.Trim() && 
                    x.Password == request.Password)), 
                Times.Once);

            _userProfileService.Verify(x => x.GetUserRolesAsync(loginUserInfo.Id), Times.Once);
            _jwt.Verify(
                x => x.CreateTokenAsync(
                    loginUserInfo.Id, 
                    loginUserInfo.Email, 
                    loginUserInfo.UserName, 
                    roles, loginUserInfo.SecurityStamp),
                Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnTokenResponse_WhenCredentialsAreValid()
        {
            var loginUserInfo = new LoginUserInfo(
                "user-id",
                "test@user.com",
                "testuser",
                "security-stamp");
            var request = new LoginRequest("testuser", "Password123!");
            var roles = new List<string> { "Admin", "User" };

            var expectedResponse = new AuthResponse("new-jwt-token", DateTime.UtcNow.AddHours(1));

            _authService.Setup(x => x.VerifyLoginCredentialsAsync(request))
                .ReturnsAsync(loginUserInfo);

            _userProfileService.Setup(x => x.GetUserRolesAsync(loginUserInfo.Id))
                .ReturnsAsync(roles);

            _jwt.Setup(x => x.CreateTokenAsync(
                    loginUserInfo.Id,
                    loginUserInfo.Email,
                    loginUserInfo.UserName,
                    roles, loginUserInfo.SecurityStamp))
                .ReturnsAsync(expectedResponse);

            var result = await _handler.HandleAsync(request);

            result.Should().BeEquivalentTo(
                expectedResponse with { SecurityStamp = "security-stamp" });

            _authService.Verify(x => x.VerifyLoginCredentialsAsync(request), Times.Once);
            _userProfileService.Verify(x => x.GetUserRolesAsync(loginUserInfo.Id), Times.Once);
            _jwt.Verify(
                x => x.CreateTokenAsync(
                    loginUserInfo.Id,
                    loginUserInfo.Email,
                    loginUserInfo.UserName,
                    roles, loginUserInfo.SecurityStamp),
                Times.Once);
        }
    }
}
