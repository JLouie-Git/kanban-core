using KanbanCore.Application.Persistence;

namespace KanbanCore.Tests.Common;

internal sealed class TestKanbanUnitOfWork : IKanbanUnitOfWork
{
    public Func<Task> Commit { get; set; } = () => Task.CompletedTask;

    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task<bool>> verifySucceeded, CancellationToken ct = default)
    {
        var result = await operation(ct);
        await Commit();
        return result;
    }

    public Task SaveChangesAsync(CancellationToken ct) => Task.CompletedTask;
}
