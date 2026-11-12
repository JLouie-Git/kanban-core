using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Activities.GetBoardList;

public sealed class GetBoardActivitiesHandler
{
    private readonly IActivityReadRepository _activities;
    private readonly IBoardRepository _boards;
    private readonly IProjectRepository _projects;
    private readonly ICurrentUser _currentUser;

    public GetBoardActivitiesHandler(
        IActivityReadRepository activities,
        IBoardRepository boards,
        IProjectRepository projects,
        ICurrentUser currentUser)
    {
        _activities = activities;
        _boards = boards;
        _projects = projects;
        _currentUser = currentUser;
    }

    public async Task<ActivityPageResponse> HandleAsync(
        Guid projectId, Guid boardId, ActivityPageRequest pagination, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        pagination.Validate();
        ActivityFilterValidator.Validate(filters);
        ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

        ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");

        await BoardAccessChecks.EnsureCanReadProjectAsync(
            _projects, projectId, _currentUser.UserId, "Board not found.", ct);
        var board = await _boards.GetBoardDetailsForUserAsync(projectId, boardId, _currentUser.UserId, ct);
        BoardAccessChecks.EnsureBoardExists(board);

        return await _activities.GetBoardPageAsync(projectId, boardId, pagination.PageSize, pagination.Cursor, ct, filters);
    }
}
