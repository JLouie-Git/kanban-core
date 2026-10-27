using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Persistence;

public interface IActivityRepository
{
    void Add(Activity activity);
}
