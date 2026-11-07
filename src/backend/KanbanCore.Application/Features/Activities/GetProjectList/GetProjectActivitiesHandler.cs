using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Activities.GetProjectList;

public sealed class GetProjectActivitiesHandler(
    IActivityReadRepository activities, IProjectRepository projects, ICurrentUser currentUser)
{
    public async Task<ActivityPageResponse> HandleAsync(
        Guid projectId, ActivityPageRequest pagination, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        pagination.Validate();
        ActivityFilterValidator.Validate(filters);
        ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

        await BoardAccessChecks.EnsureCanReadProjectAsync(
            projects, projectId, currentUser.UserId, "Project not found.", ct);

        return await activities.GetProjectPageAsync(projectId, pagination.PageSize, pagination.Cursor, ct, filters);
    }
}
