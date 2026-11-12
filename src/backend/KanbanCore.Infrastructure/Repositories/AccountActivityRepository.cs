using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;

namespace KanbanCore.Infrastructure.Repositories;

internal sealed class AccountActivityRepository : IAccountActivityRepository
{
    private readonly AppDbContext _db;

    public AccountActivityRepository(AppDbContext db)
    {
        _db = db;
    }

    public void Add(AccountActivity activity) => _db.AccountActivities.Add(activity);
}
