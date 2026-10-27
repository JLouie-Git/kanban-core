using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;

namespace KanbanCore.Infrastructure.Repositories;

public sealed class ActivityRepository(KanbanDbContext db) : IActivityRepository
{
    public void Add(Activity activity) => db.Activities.Add(activity);
}
