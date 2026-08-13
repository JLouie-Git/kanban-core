namespace KanbanCore.Application.Common.Abstractions
{
    public interface IAuthTransaction
    {
        Task<T> ExecuteAsync<T>(
            Func<CancellationToken, Task<T>> operation,
            Func<CancellationToken, Task<bool>> verifySucceeded,
            CancellationToken ct = default);
    }
}
