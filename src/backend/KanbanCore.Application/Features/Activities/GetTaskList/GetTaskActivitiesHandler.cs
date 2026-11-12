using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Activities.GetTaskList;

public sealed class GetTaskActivitiesHandler
{
    private readonly IActivityReadRepository _activities;
    private readonly IBoardReadAccessService _boardAccess;
    private readonly ITaskRepository _tasks;
    private readonly ICurrentUser _currentUser;

    public GetTaskActivitiesHandler(
        IActivityReadRepository activities,
        IBoardReadAccessService boardAccess,
        ITaskRepository tasks,
        ICurrentUser currentUser)
    {
        _activities = activities;
        _boardAccess = boardAccess;
        _tasks = tasks;
        _currentUser = currentUser;
    }

    public async Task<ActivityPageResponse> HandleAsync(
        Guid boardId, Guid taskId, ActivityPageRequest pagination, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        pagination.Validate();
        ActivityFilterValidator.Validate(filters);
        ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");

        ValidationHelper.EnsureIdProvided(taskId, nameof(taskId), "Task");

        await _boardAccess.EnsureCanReadBoardAsync(boardId, _currentUser.UserId, "Task not found.", ct);
        var task = await _tasks.GetDetailsForUserAsync(boardId, taskId, _currentUser.UserId, ct);
        TaskAccessChecks.EnsureTaskExists(task);

        return await _activities.GetTaskPageAsync(boardId, taskId, pagination.PageSize, pagination.Cursor, ct, filters);
    }
}
