using System.Security.Cryptography;
using System.Text;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Services
{
    public sealed class RefreshTokenService : IRefreshTokenService
    {
        private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(14);
        private readonly AppDbContext _db;
        private readonly IJwtTokenService _jwt;
        private readonly UserManager<ApplicationUser> _userManager;

        public RefreshTokenService(
            AppDbContext db,
            IJwtTokenService jwt,
            UserManager<ApplicationUser> userManager)
        {
            _db = db;
            _jwt = jwt;
            _userManager = userManager;
        }

        public async Task<string> CreateAsync(string userId, CancellationToken ct = default)
        {
            var rawToken = CreateRawToken();
            var token = new RefreshToken
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                TokenHash = HashToken(rawToken),
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.Add(RefreshTokenLifetime)
            };

            _db.RefreshTokens.Add(token);
            await _db.SaveChangesAsync(ct);

            return rawToken;
        }

        public async Task<AuthResponse> RotateAsync(string refreshToken, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(refreshToken))
                throw new UnauthorizedAccessException("Invalid refresh token.");

            var tokenHash = HashToken(refreshToken);
            var now = DateTime.UtcNow;
            var existing = await _db.RefreshTokens
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.TokenHash == tokenHash, ct);

            if (existing is null || existing.RevokedAt is not null || existing.ExpiresAt <= now)
                throw new UnauthorizedAccessException("Invalid refresh token.");

            var user = await _userManager.FindByIdAsync(existing.UserId)
                ?? throw new UnauthorizedAccessException("Invalid refresh token.");

            if (!user.IsActive)
                throw new UnauthorizedAccessException("User account is inactive.");

            var nextRawToken = CreateRawToken();
            var nextHash = HashToken(nextRawToken);

            await using var transaction = await _db.Database.BeginTransactionAsync(ct);
            var claimedRows = await _db.RefreshTokens
                .Where(x =>
                    x.TokenHash == tokenHash &&
                    x.RevokedAt == null &&
                    x.ExpiresAt > now)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.RevokedAt, now)
                    .SetProperty(x => x.ReplacedByTokenHash, nextHash), ct);

            if (claimedRows != 1)
                throw new UnauthorizedAccessException("Invalid refresh token.");

            _db.RefreshTokens.Add(new RefreshToken
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                TokenHash = nextHash,
                CreatedAt = now,
                ExpiresAt = now.Add(RefreshTokenLifetime)
            });

            var roles = await _userManager.GetRolesAsync(user);
            var auth = await _jwt.CreateTokenAsync(user.Id, user.Email!, user.UserName!, roles);

            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return auth with { RefreshToken = nextRawToken };
        }

        public async Task RevokeAsync(string refreshToken, CancellationToken ct = default)
        {
            var existing = await FindActiveTokenAsync(refreshToken, ct);
            existing.RevokedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        private async Task<RefreshToken> FindActiveTokenAsync(string refreshToken, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(refreshToken))
                throw new UnauthorizedAccessException("Invalid refresh token.");

            var tokenHash = HashToken(refreshToken);
            var token = await _db.RefreshTokens.FirstOrDefaultAsync(x => x.TokenHash == tokenHash, ct);

            if (token is null || !token.IsActive)
                throw new UnauthorizedAccessException("Invalid refresh token.");

            return token;
        }

        private static string CreateRawToken()
        {
            var bytes = RandomNumberGenerator.GetBytes(64);
            return Convert.ToBase64String(bytes);
        }

        private static string HashToken(string token)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
            return Convert.ToBase64String(bytes);
        }
    }
}
