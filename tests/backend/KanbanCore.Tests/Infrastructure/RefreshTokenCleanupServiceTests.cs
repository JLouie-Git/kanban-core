using FluentAssertions;
using KanbanCore.Api.Auth;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Tests.Infrastructure
{
    public sealed class RefreshTokenCleanupServiceTests
    {
        private static DbContextOptions<AppDbContext> NewOptions()
        {
            return new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(databaseName: $"refresh-token-cleanup-tests-{Guid.NewGuid()}")
                .EnableSensitiveDataLogging()
                .Options;
        }

        [Fact]
        public async Task CleanupAsync_ShouldDeleteOnlyExpiredTokensOutsideLiveReplacementChains()
        {
            var now = new DateTimeOffset(2026, 7, 7, 10, 0, 0, TimeSpan.Zero);
            var timeProvider = new FixedTimeProvider(now);
            var options = NewOptions();

            await using var db = new AppDbContext(options);
            db.RefreshTokens.AddRange(
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = "user-1",
                    TokenHash = "active-token",
                    CreatedAt = now.AddDays(-1).UtcDateTime,
                    ExpiresAt = now.AddDays(1).UtcDateTime
                },
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = "user-1",
                    TokenHash = "expired-token",
                    CreatedAt = now.AddDays(-16).UtcDateTime,
                    ExpiresAt = now.AddDays(-1).UtcDateTime
                },
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = "user-1",
                    TokenHash = "expired-predecessor",
                    ReplacedByTokenHash = "expired-middle-token",
                    CreatedAt = now.AddDays(-16).UtcDateTime,
                    ExpiresAt = now.AddDays(-1).UtcDateTime,
                    RevokedAt = now.AddDays(-8).UtcDateTime
                },
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = "user-1",
                    TokenHash = "expired-middle-token",
                    ReplacedByTokenHash = "active-replacement",
                    CreatedAt = now.AddDays(-15).UtcDateTime,
                    ExpiresAt = now.AddHours(-1).UtcDateTime,
                    RevokedAt = now.AddDays(-1).UtcDateTime
                },
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = "user-1",
                    TokenHash = "active-replacement",
                    CreatedAt = now.AddDays(-1).UtcDateTime,
                    ExpiresAt = now.AddDays(13).UtcDateTime
                },
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = "user-1",
                    TokenHash = "recently-revoked-token",
                    CreatedAt = now.AddDays(-1).UtcDateTime,
                    ExpiresAt = now.AddDays(1).UtcDateTime,
                    RevokedAt = now.AddDays(-2).UtcDateTime
                },
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = "user-1",
                    TokenHash = "old-revoked-token",
                    CreatedAt = now.AddDays(-10).UtcDateTime,
                    ExpiresAt = now.AddDays(1).UtcDateTime,
                    RevokedAt = now.AddDays(-8).UtcDateTime
                });
            await db.SaveChangesAsync();

            var service = new RefreshTokenCleanupService(db, timeProvider);

            var deletedCount = await service.CleanupAsync();

            deletedCount.Should().Be(1);
            var tokenHashes = await db.RefreshTokens
                .AsNoTracking()
                .Select(token => token.TokenHash)
                .ToListAsync();
            tokenHashes.Should().BeEquivalentTo(
                "active-token",
                "recently-revoked-token",
                "old-revoked-token",
                "expired-predecessor",
                "expired-middle-token",
                "active-replacement");
        }

        [Fact]
        public void CleanupInterval_ShouldRunWeekly()
        {
            RefreshTokenCleanupHostedService.CleanupInterval.Should().Be(TimeSpan.FromDays(7));
        }

        private sealed class FixedTimeProvider : TimeProvider
        {
            private readonly DateTimeOffset _now;

            public FixedTimeProvider(DateTimeOffset now)
            {
                _now = now;
            }

            public override DateTimeOffset GetUtcNow() => _now;
        }
    }
}
