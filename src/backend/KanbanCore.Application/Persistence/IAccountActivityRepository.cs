using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Persistence;

public interface IAccountActivityRepository
{
    void Add(AccountActivity activity);
}
