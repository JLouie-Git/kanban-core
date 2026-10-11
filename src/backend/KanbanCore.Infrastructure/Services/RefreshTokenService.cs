using KanbanCore.Infrastructure.Options;
using System.Security.Cryptography;
using System.Text;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Data;

namespace KanbanCore.Infrastructure.Services
{
    public sealed class RefreshTokenService : IRefreshTokenService
    {
        private readonly ISecurityEventWriter _securityEvents;
        private readonly TimeSpan _refreshTokenLifetime;
        private readonly AppDbContext _db;
        private readonly IJwtTokenService _jwt;
        private readonly UserManager<ApplicationUser> _userManager;

        public RefreshTokenService(
            AppDbContext db,
            IJwtTokenService jwt,
            UserManager<ApplicationUser> userManager,
            IOptions<RefreshTokenOptions> options,
            ISecurityEventWriter securityEvents)
        {
            _securityEvents = securityEvents;
            _db = db;
            _jwt = jwt;
            _userManager = userManager;
            _refreshTokenLifetime = TimeSpan.FromDays(options.Value.LifetimeDays);
        }

        public async Task<string> CreateAsync(string userId, CancellationToken ct = default)
        {
            var user = await _userManager.FindByIdAsync(userId)
                ?? throw new UnauthorizedAccessException("Invalid user.");

            return await CreateAsync(userId, user.SecurityStamp!, ct);
        }

        public async Task<string> CreateAsync(
            string userId,
            string securityStamp,
            CancellationToken ct = default)
        {
            var rawToken = CreateRawToken();
            var token = new RefreshToken
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                TokenHash = HashToken(rawToken),
                SecurityStamp = securityStamp,
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.Add(_refreshTokenLifetime)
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

            if (existing?.ReplacedByTokenHash is not null)
            {
                await RevokeReplacementChainAsync(existing, now, ct);
                throw new UnauthorizedAccessException("Invalid refresh token.");
            }

            if (existing is null || existing.RevokedAt is not null || existing.ExpiresAt <= now)
                throw new UnauthorizedAccessException("Invalid refresh token.");

            var user = await _userManager.FindByIdAsync(existing.UserId)
                ?? throw new UnauthorizedAccessException("Invalid refresh token.");

            if (!user.IsActive)
                throw new UnauthorizedAccessException("User account is inactive.");

            if (existing.SecurityStamp is null ||
                !string.Equals(existing.SecurityStamp, user.SecurityStamp, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("Invalid refresh token.");
            }

            var nextRawToken = CreateRawToken();
            var nextHash = HashToken(nextRawToken);

            var strategy = _db.Database.CreateExecutionStrategy();
            RotationAttempt? rotation = null;
            // Claim the current token and create its replacement in one transaction.
            async Task<bool> RotateTokenAsync(CancellationToken transactionCt)
            {
                _db.ChangeTracker.Clear();
                var claimedRows = await _db.RefreshTokens
                    .Where(x =>
                        x.TokenHash == tokenHash &&
                        x.RevokedAt == null &&
                        x.ExpiresAt > now)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.RevokedAt, now)
                        .SetProperty(x => x.ReplacedByTokenHash, nextHash), transactionCt);

                if (claimedRows != 1)
                {
                    rotation = new RotationAttempt(null, ClaimFailed: true);
                    return true;
                }

                _db.RefreshTokens.Add(new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = user.Id,
                    TokenHash = nextHash,
                    SecurityStamp = existing.SecurityStamp,
                    CreatedAt = now,
                    ExpiresAt = now.Add(_refreshTokenLifetime)
                });

                var roles = await _userManager.GetRolesAsync(user);
                var auth = await _jwt.CreateTokenAsync(user.Id, user.Email!, user.UserName!, roles, existing.SecurityStamp);

                await _db.SaveChangesAsync(transactionCt);
                rotation = new RotationAttempt(
                    auth with { RefreshToken = nextRawToken },
                    ClaimFailed: false);
                return true;
            }

            // Confirm the replacement chain after an uncertain commit.
            async Task<bool> VerifyRotationCommittedAsync(CancellationToken verificationCt)
                => await RotationWasCommittedAsync(
                    tokenHash,
                    nextHash,
                    user.Id,
                    verificationCt);

            await strategy.ExecuteInTransactionAsync(
                operation: RotateTokenAsync,
                verifySucceeded: VerifyRotationCommittedAsync,
                cancellationToken: ct);

            if (rotation?.Auth is not null)
                return rotation.Auth;

            if (rotation?.ClaimFailed == true)
            {
                _db.ChangeTracker.Clear();
                var replayedToken = await _db.RefreshTokens
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.TokenHash == tokenHash, ct);

                if (replayedToken?.ReplacedByTokenHash is not null)
                    await RevokeReplacementChainAsync(replayedToken, DateTime.UtcNow, ct);
            }

            throw new UnauthorizedAccessException("Invalid refresh token.");
        }

        private Task<bool> RotationWasCommittedAsync(
            string tokenHash,
            string replacementHash,
            string userId,
            CancellationToken ct)
            => _db.RefreshTokens
                .AsNoTracking()
                .AnyAsync(token =>
                    token.TokenHash == tokenHash &&
                    token.ReplacedByTokenHash == replacementHash &&
                    _db.RefreshTokens.Any(replacement =>
                        replacement.TokenHash == replacementHash &&
                        replacement.UserId == userId),
                    ct);

        private sealed record RotationAttempt(AuthResponse? Auth, bool ClaimFailed);

        private async Task RevokeReplacementChainAsync(
            RefreshToken replayedToken,
            DateTime revokedAt,
            CancellationToken ct)
        {
            _securityEvents.Write(new(SecurityAction.RefreshTokenReplayDetected, SecurityOutcome.Detected,
                replayedToken.UserId, ResourceId: replayedToken.Id));
            var strategy = _db.Database.CreateExecutionStrategy();
            // Revoke the replacement chain within each serializable retry attempt.
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                await using var transaction = await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable,
                    ct);

                var nextHash = replayedToken.ReplacedByTokenHash;
                var visitedHashes = new HashSet<string>(StringComparer.Ordinal);

                while (nextHash is not null && visitedHashes.Add(nextHash))
                {
                    var replacement = await _db.RefreshTokens
                        .SingleOrDefaultAsync(token =>
                            token.TokenHash == nextHash &&
                            token.UserId == replayedToken.UserId,
                            ct);

                    if (replacement is null)
                        break;

                    if (replacement.RevokedAt is null)
                        replacement.RevokedAt = revokedAt;

                    nextHash = replacement.ReplacedByTokenHash;
                }

                await _db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            });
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
