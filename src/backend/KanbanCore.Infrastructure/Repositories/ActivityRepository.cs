using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Repositories;

public sealed class ActivityRepository : IActivityRepository
{
    private readonly KanbanDbContext _db;

    public ActivityRepository(KanbanDbContext db)
    {
        _db = db;
    }

    public Task DeleteTaskHistoryAsync(Guid taskId, CancellationToken ct)
    {
        if (_db.UnitOfWorkTransaction is null ||
            !ReferenceEquals(_db.Database.CurrentTransaction, _db.UnitOfWorkTransaction))
            throw new InvalidOperationException("Task history cleanup requires the Kanban unit-of-work transaction.");

        return _db.Activities.Where(activity => activity.TaskId == taskId).ExecuteDeleteAsync(ct);
    }

    public void Add(Activity activity) => _db.Activities.Add(activity);

    public Task<bool> ExistsAsync(Guid activityId, CancellationToken ct)
        => _db.Activities.AsNoTracking().AnyAsync(activity => activity.Id == activityId, ct);
}
