using System.Data;
using KanbanCore.Application.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KanbanCore.Infrastructure.Persistence;

public sealed class KanbanUnitOfWork : IKanbanUnitOfWork
{
    private readonly KanbanDbContext _db;

    public KanbanUnitOfWork(KanbanDbContext db)
    {
        _db = db;
    }

    public async Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task<bool>> verifySucceeded,
        CancellationToken ct = default)
    {
        if (_db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("A Kanban unit of work cannot start inside an existing transaction.");

        var strategy = _db.Database.CreateExecutionStrategy();
        var attempt = 0;

        // Replay the whole workflow after rollback, without retaining writes from a failed attempt.
        Task<T> ExecuteOperationAsync(
            (Func<CancellationToken, Task<T>> Operation, Func<CancellationToken, Task<bool>> VerifySucceeded) state,
            CancellationToken transactionCt) {
            if (attempt++ > 0)
                _db.ChangeTracker.Clear();

            _db.UnitOfWorkTransaction = _db.Database.CurrentTransaction
                ?? throw new InvalidOperationException("The Kanban unit of work requires an active transaction.");
            return state.Operation(transactionCt);
        }

        // A lost commit acknowledgement must not replay an already committed workflow.
        Task<bool> VerifyOperationCommittedAsync(
            (Func<CancellationToken, Task<T>> Operation, Func<CancellationToken, Task<bool>> VerifySucceeded) state,
            CancellationToken verificationCt) {
            _db.ChangeTracker.Clear();
            return state.VerifySucceeded(verificationCt);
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
            _db.ChangeTracker.Clear();
            throw;
        } finally {
            _db.UnitOfWorkTransaction = null;
        }
    }

    public Task SaveChangesAsync(CancellationToken ct)
    {
        if (_db.UnitOfWorkTransaction is null ||
            !ReferenceEquals(_db.Database.CurrentTransaction, _db.UnitOfWorkTransaction))
            throw new InvalidOperationException("Kanban unit-of-work saves require its owned transaction.");

        return _db.SaveChangesAsync(ct);
    }
}
