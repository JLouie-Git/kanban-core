using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Services
{
    public sealed class RefreshTokenCleanupService
    {
        private readonly AppDbContext _db;
        private readonly TimeProvider _timeProvider;

        public RefreshTokenCleanupService(AppDbContext db, TimeProvider timeProvider)
        {
            _db = db;
            _timeProvider = timeProvider;
        }

        public async Task<int> CleanupAsync(CancellationToken ct = default)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var tokens = await _db.RefreshTokens
                .AsNoTracking()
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
                return 0;

            var staleTokenQuery = _db.RefreshTokens
                .Where(token => staleTokenIds.Contains(token.Id));

            if (_db.Database.IsRelational())
            {
                return await staleTokenQuery.ExecuteDeleteAsync(ct);
            }

            var staleTokens = await staleTokenQuery.ToListAsync(ct);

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
