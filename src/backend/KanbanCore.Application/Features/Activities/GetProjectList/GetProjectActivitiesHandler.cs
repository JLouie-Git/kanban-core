using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Activities.GetProjectList;

public sealed class GetProjectActivitiesHandler(
    IActivityReadRepository activities, IProjectRepository projects, ICurrentUser currentUser)
{
    public async Task<PagedResponse<ActivityResponse>> HandleAsync(
        Guid projectId, PaginationRequest pagination, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        PaginationValidator.Validate(pagination);
        ActivityFilterValidator.Validate(filters);
        ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

        await BoardAccessChecks.EnsureCanReadProjectAsync(
            projects, projectId, currentUser.UserId, "Project not found.", ct);

        return await activities.GetProjectPageAsync(projectId, pagination.Page, pagination.PageSize, ct, filters);
    }
}
