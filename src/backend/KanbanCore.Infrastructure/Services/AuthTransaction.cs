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

            // Clear tracked state before each transaction attempt.
            async Task<bool> ExecuteOperationAsync(CancellationToken transactionCt)
            {
                _db.ChangeTracker.Clear();
                operationResult = await operation(transactionCt);
                return true;
            }

            // Verify commit success using fresh database state.
            async Task<bool> VerifyOperationCommittedAsync(CancellationToken verificationCt)
            {
                _db.ChangeTracker.Clear();
                return await verifySucceeded(verificationCt);
            }

            await strategy.ExecuteInTransactionAsync(
                operation: ExecuteOperationAsync,
                verifySucceeded: VerifyOperationCommittedAsync,
                cancellationToken: ct);

            return operationResult!;
        }
    }
}
