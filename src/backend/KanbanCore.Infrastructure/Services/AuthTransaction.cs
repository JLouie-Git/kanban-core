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
            Func<CancellationToken, Task<bool>> verifySucceeded,
            CancellationToken ct = default)
        {
            var strategy = _db.Database.CreateExecutionStrategy();
            T? operationResult = default;

            await strategy.ExecuteInTransactionAsync(
                async transactionCt =>
                {
                    operationResult = await operation(transactionCt);
                    return true;
                },
                verifySucceeded,
                ct);

            return operationResult!;
        }
    }
}
