using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Services
{
    public sealed class RefreshTokenCleanupService
    {
        public static readonly TimeSpan RevokedTokenRetention = TimeSpan.FromDays(7);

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
            var revokedBefore = now.Subtract(RevokedTokenRetention);
            var staleTokenQuery = _db.RefreshTokens
                .Where(token =>
                    token.ExpiresAt <= now ||
                    (token.RevokedAt != null && token.RevokedAt <= revokedBefore));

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
    }
}
