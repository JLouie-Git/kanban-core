using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Services
{
    public sealed class AuthTransaction : IAuthTransaction
    {
        private readonly AppDbContext _db;

        public AuthTransaction(AppDbContext db)
        {
            _db = db;
        }

        public async Task<T> ExecuteAsync<T>(
            Func<CancellationToken, Task<T>> operation,
            CancellationToken ct = default)
        {
            var strategy = _db.Database.CreateExecutionStrategy();

            return await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _db.Database.BeginTransactionAsync(ct);
                var result = await operation(ct);
                await transaction.CommitAsync(ct);

                return result;
            });
        }
    }
}
