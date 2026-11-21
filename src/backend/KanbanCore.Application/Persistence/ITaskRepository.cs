using KanbanCore.Application.Common.History;
using KanbanCore.Application.Features.Me.GetDashboardTasks;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.GetList;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Features.Tasks.Delete;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Application.Features.Tasks.Position;
using KanbanCore.Application.Features.Tasks.ActiveState;

namespace KanbanCore.Application.Persistence
{
    public interface ITaskRepository
    {
        Task<IReadOnlyList<DashboardTaskDto>> GetAssignedTaskPreviewAsync(
            string userId,
            StatusOutcome? outcome,
            int limit,
            CancellationToken ct);

        Task<Dictionary<DateOnly, long>> CountAssignedTaskCompletionsByPeriodAsync(
            string userId, DateTime startUtc, DateTime endUtc, HistoryDateRange range, CancellationToken ct);

        Task<Board?> GetBoardForTaskCreateAsync(
            Guid boardId,
            Guid columnId,
            string userId,
            CancellationToken ct);

        Task<TaskDetailsReadModel?> GetDetailsForUserAsync(
            Guid boardId,
            Guid taskId,
            string userId,
            CancellationToken ct);

        Task<IReadOnlyList<TaskListItemReadModel>?> GetTasksForColumnForUserAsync(
            Guid boardId,
            Guid columnId,
            string userId,
            CancellationToken ct);

        Task<TaskItem?> GetTaskForUpdateAsync(
            Guid boardId,
            Guid taskId,
            string userId,
            CancellationToken ct);

        Task<bool> TaskVersionMatchesAsync(Guid taskId, uint version, CancellationToken ct);

        Task<TaskUpdateContext?> GetTaskUpdateContextAsync(
            Guid boardId, Guid taskId, string userId, Guid statusId, string title, string? assigneeUserId, CancellationToken ct);

        Task<bool> TaskExistsAsync(Guid taskId, CancellationToken ct);

        Task<TaskPositionContext?> GetTaskPositionContextAsync(
            Guid boardId, Guid taskId, string userId, Guid targetColumnId, CancellationToken ct);

        Task<TaskActiveStateContext?> GetTaskActiveStateContextAsync(
            Guid boardId, Guid taskId, string userId, CancellationToken ct);

        Task<TaskWorkflowState> GetWorkflowStateAsync(Guid taskId, CancellationToken ct);

        Task<IReadOnlyList<TaskWorkflowState>> GetWorkflowStatesForStatusAsync(Guid statusId, CancellationToken ct);

        Task<bool> StatusExistsForBoardAsync(
            Guid boardId,
            Guid statusId,
            CancellationToken ct);

        Task<bool> TaskTitleExistsAsync(
            Guid boardId,
            string title,
            Guid excludedTaskId,
            CancellationToken ct);

        Task<bool> ActiveProjectMemberExistsAsync(
            Guid projectId,
            string userId,
            CancellationToken ct);

        Task<TaskDeletionContext?> GetTaskForDeletionAsync(
            Guid boardId,
            Guid taskId,
            string userId,
            CancellationToken ct);

        Task<Status> AddAtOrderAsync(TaskItem task, CancellationToken ct);

        Task MoveToPositionAsync(
            TaskItem task,
            Guid targetColumnId,
            int order,
            uint version,
            CancellationToken ct);

        Task DeleteAndCompactAsync(
            TaskItem task,
            uint version,
            CancellationToken ct);

        void SetOriginalXmin(TaskItem task, uint version);

        Task SaveChangesAsync(CancellationToken ct);
    }
}
