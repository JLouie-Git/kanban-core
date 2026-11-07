using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;

namespace KanbanCore.Infrastructure.Repositories;

internal sealed class AccountActivityRepository(AppDbContext db) : IAccountActivityRepository
{
    public void Add(AccountActivity activity) => db.AccountActivities.Add(activity);
}
