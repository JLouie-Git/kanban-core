using KanbanCore.Infrastructure.Options;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;

namespace KanbanCore.Tests.Infrastructure
{
    public sealed class RefreshTokenServiceTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly AppDbContext _db;

        public RefreshTokenServiceTests()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection)
                .Options;

            _db = new AppDbContext(options);
            _db.Database.EnsureCreated();
        }

        [Fact]
        public async Task RotateAsync_ShouldRejectReplayOfAlreadyRotatedToken()
        {
            var user = new ApplicationUser
            {
                Id = "user-1",
                Email = "user@test.com",
                UserName = "test-user",
                SecurityStamp = "security-stamp"
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            var userManager = CreateUserManagerMock();
            userManager.Setup(x => x.FindByIdAsync(user.Id)).ReturnsAsync(user);
            userManager.Setup(x => x.GetRolesAsync(user)).ReturnsAsync(["User"]);

            var jwt = new Mock<IJwtTokenService>();
            jwt.Setup(x => x.CreateTokenAsync(user.Id, user.Email, user.UserName, It.IsAny<IEnumerable<string>>(), It.IsAny<string>()))
                .ReturnsAsync(new AuthResponse("access-token", DateTime.UtcNow.AddMinutes(5)));

            var service = new RefreshTokenService(_db, jwt.Object, userManager.Object,
                Options.Create(new RefreshTokenOptions()), Mock.Of<ISecurityEventWriter>());
            var refreshToken = await service.CreateAsync(user.Id);

            var firstRotation = await service.RotateAsync(refreshToken);
            var replay = () => service.RotateAsync(refreshToken);

            firstRotation.RefreshToken.Should().NotBeNullOrWhiteSpace();
            await replay.Should().ThrowAsync<UnauthorizedAccessException>()
                .WithMessage("Invalid refresh token.");

            var activeTokens = await _db.RefreshTokens.CountAsync(x =>
                x.UserId == user.Id &&
                x.RevokedAt == null &&
                x.ExpiresAt > DateTime.UtcNow);

            activeTokens.Should().Be(0);
            jwt.Verify(
                x => x.CreateTokenAsync(user.Id, user.Email, user.UserName, It.IsAny<IEnumerable<string>>(), It.IsAny<string>()),
                Times.Once);
        }

        [Fact]
        public async Task RotateAsync_ShouldRevokeEntireReplacementChain_WhenAncestorIsReplayed()
        {
            var user = new ApplicationUser
            {
                Id = "user-family",
                Email = "family@test.com",
                UserName = "family-user",
                SecurityStamp = "security-stamp"
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            var userManager = CreateUserManagerMock();
            userManager.Setup(x => x.FindByIdAsync(user.Id)).ReturnsAsync(user);
            userManager.Setup(x => x.GetRolesAsync(user)).ReturnsAsync(["User"]);

            var jwt = new Mock<IJwtTokenService>();
            jwt.Setup(x => x.CreateTokenAsync(user.Id, user.Email, user.UserName, It.IsAny<IEnumerable<string>>(), It.IsAny<string>()))
                .ReturnsAsync(new AuthResponse("access-token", DateTime.UtcNow.AddMinutes(5)));

            var service = new RefreshTokenService(_db, jwt.Object, userManager.Object,
                Options.Create(new RefreshTokenOptions()), Mock.Of<ISecurityEventWriter>());
            var originalToken = await service.CreateAsync(user.Id);
            var independentSessionToken = await service.CreateAsync(user.Id);
            var firstRotation = await service.RotateAsync(originalToken);
            var secondRotation = await service.RotateAsync(firstRotation.RefreshToken!);

            var replay = () => service.RotateAsync(originalToken);

            await replay.Should().ThrowAsync<UnauthorizedAccessException>()
                .WithMessage("Invalid refresh token.");
            var activeTokens = await _db.RefreshTokens.CountAsync(token =>
                token.UserId == user.Id &&
                token.RevokedAt == null &&
                token.ExpiresAt > DateTime.UtcNow);
            activeTokens.Should().Be(1);

            var rotateLatest = () => service.RotateAsync(secondRotation.RefreshToken!);
            await rotateLatest.Should().ThrowAsync<UnauthorizedAccessException>()
                .WithMessage("Invalid refresh token.");
            (await service.RotateAsync(independentSessionToken)).RefreshToken
                .Should().NotBeNullOrWhiteSpace();
        }

        [Fact]
        public async Task RotateAsync_ShouldRejectTokenIssuedFromPrePasswordChangeSecurityStamp()
        {
            var user = new ApplicationUser
            {
                Id = "password-race-user",
                Email = "password-race@test.com",
                UserName = "password-race-user",
                SecurityStamp = "new-security-stamp"
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            var userManager = CreateUserManagerMock();
            userManager.Setup(x => x.FindByIdAsync(user.Id)).ReturnsAsync(user);
            var jwt = new Mock<IJwtTokenService>();
            var service = new RefreshTokenService(_db, jwt.Object, userManager.Object,
                Options.Create(new RefreshTokenOptions()), Mock.Of<ISecurityEventWriter>());

            var refreshToken = await service.CreateAsync(
                user.Id,
                "old-security-stamp");

            var rotate = () => service.RotateAsync(refreshToken);

            await rotate.Should().ThrowAsync<UnauthorizedAccessException>()
                .WithMessage("Invalid refresh token.");
            jwt.Verify(
                x => x.CreateTokenAsync(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<IEnumerable<string>>(), It.IsAny<string>()),
                Times.Never);
        }

        public void Dispose()
        {
            _db.Dispose();
            _connection.Dispose();
        }

        private static Mock<UserManager<ApplicationUser>> CreateUserManagerMock()
        {
            var store = new Mock<IUserStore<ApplicationUser>>();

            return new Mock<UserManager<ApplicationUser>>(
                store.Object,
                null!,
                null!,
                Array.Empty<IUserValidator<ApplicationUser>>(),
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                null!,
                null!,
                null!,
                null!);
        }
    }
}
