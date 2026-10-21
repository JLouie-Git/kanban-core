using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Persistence;

public interface ITaskCommentRepository
{
    Task<IReadOnlyList<TaskComment>> GetListAsync(Guid taskId, CancellationToken ct);
    Task<TaskComment?> GetAsync(Guid taskId, Guid commentId, CancellationToken ct);
    Task<bool> HasRepliesAsync(Guid taskId, Guid commentId, CancellationToken ct);
    void Add(TaskComment comment);
    void Remove(TaskComment comment);
    void SetOriginalVersion(TaskComment comment, uint version);
    Task SaveChangesAsync(CancellationToken ct);
}
