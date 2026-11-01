using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Activities.GetTaskList;

public sealed class GetTaskActivitiesHandler(
    IActivityReadRepository activities, IBoardReadAccessService boardAccess, ITaskRepository tasks, ICurrentUser currentUser)
{
    public async Task<PagedResponse<ActivityResponse>> HandleAsync(
        Guid boardId, Guid taskId, PaginationRequest pagination, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        PaginationValidator.Validate(pagination);
        ActivityFilterValidator.Validate(filters);
        ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");

        ValidationHelper.EnsureIdProvided(taskId, nameof(taskId), "Task");

        await boardAccess.EnsureCanReadBoardAsync(boardId, currentUser.UserId, "Task not found.", ct);
        var task = await tasks.GetDetailsForUserAsync(boardId, taskId, currentUser.UserId, ct);
        if (task is null)
            throw new NotFoundException("Task not found.");

        return await activities.GetTaskPageAsync(boardId, taskId, pagination.Page, pagination.PageSize, ct, filters);
    }
}
