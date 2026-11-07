using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Activities.GetTaskList;

public sealed class GetTaskActivitiesHandler(
    IActivityReadRepository activities, IBoardReadAccessService boardAccess, ITaskRepository tasks, ICurrentUser currentUser)
{
    public async Task<ActivityPageResponse> HandleAsync(
        Guid boardId, Guid taskId, ActivityPageRequest pagination, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        pagination.Validate();
        ActivityFilterValidator.Validate(filters);
        ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");

        ValidationHelper.EnsureIdProvided(taskId, nameof(taskId), "Task");

        await boardAccess.EnsureCanReadBoardAsync(boardId, currentUser.UserId, "Task not found.", ct);
        var task = await tasks.GetDetailsForUserAsync(boardId, taskId, currentUser.UserId, ct);
        TaskAccessChecks.EnsureTaskExists(task);

        return await activities.GetTaskPageAsync(boardId, taskId, pagination.PageSize, pagination.Cursor, ct, filters);
    }
}
