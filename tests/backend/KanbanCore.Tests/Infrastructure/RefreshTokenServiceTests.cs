using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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
                UserName = "test-user"
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            var userManager = CreateUserManagerMock();
            userManager.Setup(x => x.FindByIdAsync(user.Id)).ReturnsAsync(user);
            userManager.Setup(x => x.GetRolesAsync(user)).ReturnsAsync(["User"]);

            var jwt = new Mock<IJwtTokenService>();
            jwt.Setup(x => x.CreateTokenAsync(user.Id, user.Email, user.UserName, It.IsAny<IEnumerable<string>>()))
                .ReturnsAsync(new AuthResponse("access-token", DateTime.UtcNow.AddMinutes(5)));

            var service = new RefreshTokenService(_db, jwt.Object, userManager.Object);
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

            activeTokens.Should().Be(1);
            jwt.Verify(
                x => x.CreateTokenAsync(user.Id, user.Email, user.UserName, It.IsAny<IEnumerable<string>>()),
                Times.Once);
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
