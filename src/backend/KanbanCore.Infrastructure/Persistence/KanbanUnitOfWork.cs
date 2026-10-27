using System.Data;
using KanbanCore.Application.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KanbanCore.Infrastructure.Persistence;

public sealed class KanbanUnitOfWork(KanbanDbContext db) : IKanbanUnitOfWork
{
    public async Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task<bool>> verifySucceeded,
        CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("A Kanban unit of work cannot start inside an existing transaction.");

        var strategy = db.Database.CreateExecutionStrategy();
        var attempt = 0;

        // Replay the whole workflow after rollback, without retaining writes from a failed attempt.
        async Task<T> ExecuteOperationAsync(
            (Func<CancellationToken, Task<T>> Operation, Func<CancellationToken, Task<bool>> VerifySucceeded) state,
            CancellationToken transactionCt) {
            if (attempt++ > 0)
                db.ChangeTracker.Clear();

            db.UnitOfWorkTransaction = db.Database.CurrentTransaction
                ?? throw new InvalidOperationException("The Kanban unit of work requires an active transaction.");
            return await state.Operation(transactionCt);
        }

        // A lost commit acknowledgement must not replay an already committed workflow.
        async Task<bool> VerifyOperationCommittedAsync(
            (Func<CancellationToken, Task<T>> Operation, Func<CancellationToken, Task<bool>> VerifySucceeded) state,
            CancellationToken verificationCt) {
            db.ChangeTracker.Clear();
            return await state.VerifySucceeded(verificationCt);
        }

        try {
            return await ExecutionStrategyExtensions.ExecuteInTransactionAsync(
                strategy: strategy,
                state: (operation, verifySucceeded),
                operation: ExecuteOperationAsync,
                verifySucceeded: VerifyOperationCommittedAsync,
                beginTransaction: (context, transactionCt) =>
                    context.Database.BeginTransactionAsync(IsolationLevel.Serializable, transactionCt),
                cancellationToken: ct);
        } catch {
            // Do not allow a later save in this scope to persist abandoned workflow changes.
            db.ChangeTracker.Clear();
            throw;
        } finally {
            db.UnitOfWorkTransaction = null;
        }
    }

    public async Task SaveChangesAsync(CancellationToken ct)
    {
        if (db.UnitOfWorkTransaction is null ||
            !ReferenceEquals(db.Database.CurrentTransaction, db.UnitOfWorkTransaction))
            throw new InvalidOperationException("Kanban unit-of-work saves require its owned transaction.");

        await db.SaveChangesAsync(ct);
    }
}
