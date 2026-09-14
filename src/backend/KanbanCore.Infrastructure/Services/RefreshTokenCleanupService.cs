using KanbanCore.Infrastructure.Options;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Services
{
    public sealed class RefreshTokenCleanupService
    {
        private readonly AppDbContext _db;
        private readonly TimeProvider _timeProvider;
        private readonly TimeSpan _refreshTokenLifetime;

        public RefreshTokenCleanupService(
            AppDbContext db, TimeProvider timeProvider, IOptions<RefreshTokenOptions> options)
        {
            _db = db;
            _timeProvider = timeProvider;
            _refreshTokenLifetime = TimeSpan.FromDays(options.Value.LifetimeDays);
        }

        public async Task<int> CleanupAsync(CancellationToken ct = default)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var ancestorCutoff = now.Subtract(_refreshTokenLifetime);
            var deletedCount = await DeleteTokensAsync(
                _db.RefreshTokens.Where(token => token.ExpiresAt <= ancestorCutoff),
                ct);

            var tokens = await _db.RefreshTokens
                .AsNoTracking()
                .Where(token => token.ExpiresAt > ancestorCutoff)
                .Select(token => new TokenLink(
                    token.Id,
                    token.UserId,
                    token.TokenHash,
                    token.ReplacedByTokenHash,
                    token.ExpiresAt))
                .ToListAsync(ct);

            var predecessorsByReplacement = tokens
                .Where(token => token.ReplacedByTokenHash is not null)
                .ToLookup(
                    token => (token.UserId, TokenHash: token.ReplacedByTokenHash!),
                    token => token);
            var retainedTokenIds = tokens
                .Where(token => token.ExpiresAt > now)
                .Select(token => token.Id)
                .ToHashSet();
            var pendingTokens = new Queue<TokenLink>(
                tokens.Where(token => retainedTokenIds.Contains(token.Id)));

            while (pendingTokens.TryDequeue(out var token))
            {
                foreach (var predecessor in predecessorsByReplacement[(token.UserId, token.TokenHash)])
                {
                    if (retainedTokenIds.Add(predecessor.Id))
                        pendingTokens.Enqueue(predecessor);
                }
            }

            var staleTokenIds = tokens
                .Where(token => token.ExpiresAt <= now && !retainedTokenIds.Contains(token.Id))
                .Select(token => token.Id)
                .ToArray();

            if (staleTokenIds.Length == 0)
                return deletedCount;

            var staleTokenQuery = _db.RefreshTokens
                .Where(token => staleTokenIds.Contains(token.Id));

            return deletedCount + await DeleteTokensAsync(staleTokenQuery, ct);
        }

        private async Task<int> DeleteTokensAsync(
            IQueryable<RefreshToken> tokenQuery,
            CancellationToken ct)
        {
            if (_db.Database.IsRelational())
            {
                return await tokenQuery.ExecuteDeleteAsync(ct);
            }

            var staleTokens = await tokenQuery.ToListAsync(ct);

            if (staleTokens.Count == 0)
                return 0;

            _db.RefreshTokens.RemoveRange(staleTokens);
            await _db.SaveChangesAsync(ct);

            return staleTokens.Count;
        }

        private sealed record TokenLink(
            Guid Id,
            string UserId,
            string TokenHash,
            string? ReplacedByTokenHash,
            DateTime ExpiresAt);
    }
}
