using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Activities.GetProjectList;

public sealed class GetProjectActivitiesHandler
{
    private readonly IActivityReadRepository _activities;
    private readonly IProjectRepository _projects;
    private readonly ICurrentUser _currentUser;

    public GetProjectActivitiesHandler(
        IActivityReadRepository activities,
        IProjectRepository projects,
        ICurrentUser currentUser)
    {
        _activities = activities;
        _projects = projects;
        _currentUser = currentUser;
    }

    public async Task<ActivityPageResponse> HandleAsync(
        Guid projectId, ActivityPageRequest pagination, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        pagination.Validate();
        ActivityFilterValidator.Validate(filters);
        ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

        await BoardAccessChecks.EnsureCanReadProjectAsync(
            _projects, projectId, _currentUser.UserId, "Project not found.", ct);

        return await _activities.GetProjectPageAsync(projectId, pagination.PageSize, pagination.Cursor, ct, filters);
    }
}
