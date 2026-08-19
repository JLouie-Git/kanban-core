using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Register;
using Moq;

namespace KanbanCore.Tests.Application.Auth
{
    public class RegisterHandlerTests
    {
        private readonly Mock<IAuthService> _authService;
        private readonly Mock<IUserProfileService> _userProfileService;
        private readonly Mock<IJwtTokenService> _jwt;
        private readonly Mock<IRefreshTokenService> _refreshTokenService;
        private readonly RegisterHandler _handler;

        public RegisterHandlerTests()
        {
            _authService = new Mock<IAuthService>();
            _userProfileService = new Mock<IUserProfileService>();
            _jwt = new Mock<IJwtTokenService>();
            _refreshTokenService = new Mock<IRefreshTokenService>();

            _handler = new RegisterHandler(
                _authService.Object,
                _userProfileService.Object,
                _jwt.Object,
                CreateAuthTransaction(),
                _refreshTokenService.Object);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("test")]
        [InlineData("test@")]
        [InlineData("test@domain..com")]
        [InlineData("@domain.com")]
        [InlineData("test space@domain.com")]
        [InlineData("test@@domain.com")]
        [InlineData("John Doe <test@domain.com>")]
        public async Task HandlerAsync_ShouldThrow_WhenEmailIsInvalid(string email)
        {
            var request = new RegisterRequest(email, "validuser", "Password123!");

            Func<Task> act = () => _handler.HandlerAsync(request);

            await act.Should().ThrowAsync<InvalidInputException>()
                .WithMessage("*Invalid Email*");

            _authService.Verify(x => x.EmailExistAsync(It.IsAny<string>()), Times.Never);
            _authService.Verify(x => x.UsernameExistAsync(It.IsAny<string>()), Times.Never);
            _authService.Verify(x => x.CreateUserWithDefaultRoleAsync(It.IsAny<RegisterRequest>()), Times.Never);
            _userProfileService.Verify(x => x.GetUserRolesAsync(It.IsAny<string>()), Times.Never);
            _jwt.Verify(x => x.CreateTokenAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>>()), Times.Never);
            _refreshTokenService.Verify(x => x.CreateAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("ab")]
        [InlineData("123456789012345678901234567890123")] // 33 chars
        [InlineData("user name")]
        [InlineData("user@name")]
        [InlineData("user#name")]
        [InlineData("user$name")]
        [InlineData("user!name")]
        [InlineData("user,name")]
        [InlineData("ユーザー")]
        [InlineData("username😀")]
        public async Task HandlerAsync_ShouldThrow_WhenUsernameIsInvalid(string username)
        {
            var request = new RegisterRequest("test@test.com", username, "Password123!");

            Func<Task> act = () => _handler.HandlerAsync(request);

            await act.Should().ThrowAsync<InvalidInputException>()
                .WithMessage("*Invalid Username*");

            _authService.Verify(x => x.EmailExistAsync(It.IsAny<string>()), Times.Never);
            _authService.Verify(x => x.UsernameExistAsync(It.IsAny<string>()), Times.Never);
            _authService.Verify(x => x.CreateUserWithDefaultRoleAsync(It.IsAny<RegisterRequest>()), Times.Never);
            _userProfileService.Verify(x => x.GetUserRolesAsync(It.IsAny<string>()), Times.Never);
            _jwt.Verify(x => x.CreateTokenAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>>()), Times.Never);
            _refreshTokenService.Verify(x => x.CreateAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandlerAsync_ShouldThrowGenericConflict_WhenEmailAlreadyExists()
        {
            var request = new RegisterRequest("test@test.com", "validuser", "Password123!");

            _authService.Setup(x => x.EmailExistAsync("test@test.com"))
                .ReturnsAsync(true);

            Func<Task> act = () => _handler.HandlerAsync(request);

            await act.Should().ThrowAsync<IdentityConflictException>()
                .WithMessage("Unable to complete registration.");

            _authService.Verify(x => x.EmailExistAsync("test@test.com"), Times.Once);
            _authService.Verify(x => x.UsernameExistAsync(It.IsAny<string>()), Times.Never);
            _authService.Verify(x => x.CreateUserWithDefaultRoleAsync(It.IsAny<RegisterRequest>()), Times.Never);
            _userProfileService.Verify(x => x.GetUserRolesAsync(It.IsAny<string>()), Times.Never);
            _jwt.Verify(x => x.CreateTokenAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>>()), Times.Never);
            _refreshTokenService.Verify(x => x.CreateAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandlerAsync_ShouldThrowGenericConflict_WhenUsernameAlreadyExists()
        {
            var request = new RegisterRequest("test@test.com", "validuser", "Password123!");

            _authService.Setup(x => x.EmailExistAsync("test@test.com"))
                .ReturnsAsync(false);

            _authService.Setup(x => x.UsernameExistAsync("validuser"))
                .ReturnsAsync(true);

            Func<Task> act = () => _handler.HandlerAsync(request);

            await act.Should().ThrowAsync<IdentityConflictException>()
                .WithMessage("Unable to complete registration.");

            _authService.Verify(x => x.EmailExistAsync("test@test.com"), Times.Once);
            _authService.Verify(x => x.UsernameExistAsync("validuser"), Times.Once);
            _authService.Verify(x => x.CreateUserWithDefaultRoleAsync(It.IsAny<RegisterRequest>()), Times.Never);
            _userProfileService.Verify(x => x.GetUserRolesAsync(It.IsAny<string>()), Times.Never);
            _jwt.Verify(x => x.CreateTokenAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>>()), Times.Never);
            _refreshTokenService.Verify(x => x.CreateAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandlerAsync_ShouldTrimEmailAndUsername_BeforeCheckingAndCreatingUser()
        {
            var request = new RegisterRequest("  test@test.com  ", "  validuser  ", "Password123!");
            var userId = "user-123";
            var roles = new List<string> { "User" };
            var response = new AuthResponse("fake-token", DateTime.UtcNow);

            _authService.Setup(x => x.EmailExistAsync(It.IsAny<string>()))
                .ReturnsAsync(false);

            _authService.Setup(x => x.UsernameExistAsync(It.IsAny<string>()))
                .ReturnsAsync(false);

            _authService.Setup(x => x.CreateUserWithDefaultRoleAsync(It.IsAny<RegisterRequest>()))
                .ReturnsAsync(userId);

            _userProfileService.Setup(x => x.GetUserRolesAsync(userId))
                .ReturnsAsync(roles);

            _jwt.Setup(x => x.CreateTokenAsync(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<List<string>>()))
                .ReturnsAsync(response);
            _refreshTokenService.Setup(x => x.CreateAsync(userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync("refresh-token");

            var result = await _handler.HandlerAsync(request);

            result.Auth.Should().BeSameAs(response);
            result.RefreshToken.Should().Be("refresh-token");

            _authService.Verify(x => x.EmailExistAsync("test@test.com"), Times.Once);
            _authService.Verify(x => x.UsernameExistAsync("validuser"), Times.Once);

            _authService.Verify(x => x.CreateUserWithDefaultRoleAsync(
                It.Is<RegisterRequest>(r =>
                    r.Email == "test@test.com" &&
                    r.Username == "validuser" &&
                    r.Password == "Password123!")), Times.Once);

            _userProfileService.Verify(x => x.GetUserRolesAsync(userId), Times.Once);

            _jwt.Verify(x => x.CreateTokenAsync(
                userId,
                "test@test.com",
                "validuser",
                roles), Times.Once);
            _refreshTokenService.Verify(x => x.CreateAsync(userId, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandlerAsync_ShouldCreateUserAndReturnToken_WhenRequestIsValid()
        {
            var request = new RegisterRequest("test@test.com", "validuser", "Password123!");
            var userId = "user-123";
            var roles = new List<string> { "User" };
            var response = new AuthResponse("fake-token", DateTime.UtcNow);

            _authService.Setup(x => x.EmailExistAsync("test@test.com"))
                .ReturnsAsync(false);

            _authService.Setup(x => x.UsernameExistAsync("validuser"))
                .ReturnsAsync(false);

            _authService.Setup(x => x.CreateUserWithDefaultRoleAsync(
                    It.Is<RegisterRequest>(r =>
                        r.Email == "test@test.com" &&
                        r.Username == "validuser" &&
                        r.Password == "Password123!")))
                .ReturnsAsync(userId);

            _userProfileService.Setup(x => x.GetUserRolesAsync(userId))
                .ReturnsAsync(roles);

            _jwt.Setup(x => x.CreateTokenAsync(userId, "test@test.com", "validuser", roles))
                .ReturnsAsync(response);
            _refreshTokenService.Setup(x => x.CreateAsync(userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync("refresh-token");

            var result = await _handler.HandlerAsync(request);

            result.Auth.Should().BeSameAs(response);
            result.RefreshToken.Should().Be("refresh-token");

            _authService.Verify(x => x.EmailExistAsync("test@test.com"), Times.Once);
            _authService.Verify(x => x.UsernameExistAsync("validuser"), Times.Once);
            _authService.Verify(x => x.CreateUserWithDefaultRoleAsync(It.IsAny<RegisterRequest>()), Times.Once);
            _userProfileService.Verify(x => x.GetUserRolesAsync(userId), Times.Once);
            _jwt.Verify(x => x.CreateTokenAsync(userId, "test@test.com", "validuser", roles), Times.Once);
            _refreshTokenService.Verify(x => x.CreateAsync(userId, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandlerAsync_ShouldVerifyCommittedRegistration_WithoutRepeatingCreation()
        {
            var request = new RegisterRequest("test@test.com", "validuser", "Password123!");
            const string userId = "user-123";
            var roles = new List<string> { "User" };
            var response = new AuthResponse("fake-token", DateTime.UtcNow);
            var transaction = new Mock<IAuthTransaction>();

            _authService.Setup(x => x.EmailExistAsync(request.Email)).ReturnsAsync(false);
            _authService.Setup(x => x.UsernameExistAsync(request.Username)).ReturnsAsync(false);
            _authService.Setup(x => x.RegisteredUserMatchesAsync(userId, request.Email, request.Username))
                .ReturnsAsync(true);
            _authService.Setup(x => x.CreateUserWithDefaultRoleAsync(request)).ReturnsAsync(userId);
            _userProfileService.Setup(x => x.GetUserRolesAsync(userId)).ReturnsAsync(roles);
            _jwt.Setup(x => x.CreateTokenAsync(userId, request.Email, request.Username, roles))
                .ReturnsAsync(response);
            _refreshTokenService.Setup(x => x.CreateAsync(userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync("refresh-token");
            transaction
                .Setup(x => x.ExecuteAsync(
                    It.IsAny<Func<CancellationToken, Task<RegisterSessionResult>>>(),
                    It.IsAny<Func<CancellationToken, Task<bool>>>(),
                    It.IsAny<CancellationToken>()))
                .Returns(async (
                    Func<CancellationToken, Task<RegisterSessionResult>> operation,
                    Func<CancellationToken, Task<bool>> verifySucceeded,
                    CancellationToken ct) =>
                {
                    var result = await operation(ct);
                    (await verifySucceeded(ct)).Should().BeTrue();
                    return result;
                });

            var handler = new RegisterHandler(
                _authService.Object,
                _userProfileService.Object,
                _jwt.Object,
                transaction.Object,
                _refreshTokenService.Object);

            var result = await handler.HandlerAsync(request);

            result.Should().Be(new RegisterSessionResult(response, "refresh-token"));
            _authService.Verify(
                x => x.RegisteredUserMatchesAsync(userId, request.Email, request.Username),
                Times.Once);
            _authService.Verify(x => x.CreateUserWithDefaultRoleAsync(request), Times.Once);
            _refreshTokenService.Verify(x => x.CreateAsync(userId, It.IsAny<CancellationToken>()), Times.Once);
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
    }
}
