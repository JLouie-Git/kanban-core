using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Activities.GetProjectList;

namespace KanbanCore.Application.Persistence;

public interface IActivityReadRepository
{
    Task<PagedResponse<ActivityResponse>> GetProjectPageAsync(
        Guid projectId, int page, int pageSize, CancellationToken ct, ActivityFilterRequest? filters = null);

    Task<PagedResponse<ActivityResponse>> GetBoardPageAsync(
        Guid projectId, Guid boardId, int page, int pageSize, CancellationToken ct, ActivityFilterRequest? filters = null);

    Task<PagedResponse<ActivityResponse>> GetTaskPageAsync(
        Guid boardId, Guid taskId, int page, int pageSize, CancellationToken ct, ActivityFilterRequest? filters = null);
}
