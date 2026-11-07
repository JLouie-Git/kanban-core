using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Repositories;

public sealed class ActivityRepository(KanbanDbContext db) : IActivityRepository
{
    public Task DeleteTaskHistoryAsync(Guid taskId, CancellationToken ct)
    {
        if (db.UnitOfWorkTransaction is null ||
            !ReferenceEquals(db.Database.CurrentTransaction, db.UnitOfWorkTransaction))
            throw new InvalidOperationException("Task history cleanup requires the Kanban unit-of-work transaction.");

        return db.Activities.Where(activity => activity.TaskId == taskId).ExecuteDeleteAsync(ct);
    }

    public void Add(Activity activity) => db.Activities.Add(activity);

    public Task<bool> ExistsAsync(Guid activityId, CancellationToken ct)
        => db.Activities.AsNoTracking().AnyAsync(activity => activity.Id == activityId, ct);
}
