using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Persistence
{
    public interface ITaskRepository
    {
        Task<Board?> GetBoardForTaskCreateAsync(
            Guid columnId,
            string userId,
            CancellationToken ct);

        Task<TaskDetailsReadModel?> GetDetailsForUserAsync(
            Guid columnId,
            Guid taskId,
            string userId,
            CancellationToken ct);

        Task AddAtOrderAsync(TaskItem task, CancellationToken ct);

        Task SaveChangesAsync(CancellationToken ct);
    }
}
