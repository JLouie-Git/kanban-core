using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.GetList;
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

        Task<IReadOnlyList<TaskListItemReadModel>?> GetTasksForColumnForUserAsync(
            Guid columnId,
            string userId,
            CancellationToken ct);

        Task AddAtOrderAsync(TaskItem task, CancellationToken ct);

        Task SaveChangesAsync(CancellationToken ct);
    }
}
