namespace KanbanCore.Application.Persistence;

public interface IKanbanUnitOfWork
{
    // Stage and save all workflow writes inside the operation. Reload or reset mutable state on each retry.
    Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task<bool>> verifySucceeded,
        CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct);
}
