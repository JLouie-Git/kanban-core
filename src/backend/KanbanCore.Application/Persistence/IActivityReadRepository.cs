using KanbanCore.Application.Features.Activities.Common;

namespace KanbanCore.Application.Persistence;

public interface IActivityReadRepository
{
    Task<ActivityPageResponse> GetProjectPageAsync(
        Guid projectId, int pageSize, string? cursor, CancellationToken ct, ActivityFilterRequest? filters = null);

    Task<ActivityPageResponse> GetBoardPageAsync(
        Guid projectId, Guid boardId, int pageSize, string? cursor, CancellationToken ct, ActivityFilterRequest? filters = null);

    Task<ActivityPageResponse> GetTaskPageAsync(
        Guid boardId, Guid taskId, int pageSize, string? cursor, CancellationToken ct, ActivityFilterRequest? filters = null);
}
