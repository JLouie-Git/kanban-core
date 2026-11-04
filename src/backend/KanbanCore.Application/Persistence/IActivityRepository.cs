using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Persistence;

public interface IActivityRepository
{
    void Add(Activity activity);
    Task DeleteTaskHistoryAsync(Guid taskId, CancellationToken ct);
    Task<bool> ExistsAsync(Guid activityId, CancellationToken ct);
}
