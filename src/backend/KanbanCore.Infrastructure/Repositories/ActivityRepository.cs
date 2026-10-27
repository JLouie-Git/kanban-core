using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Repositories;

public sealed class ActivityRepository(KanbanDbContext db) : IActivityRepository
{
    public void Add(Activity activity) => db.Activities.Add(activity);

    public Task<bool> ExistsAsync(Guid activityId, CancellationToken ct)
        => db.Activities.AsNoTracking().AnyAsync(activity => activity.Id == activityId, ct);
}
