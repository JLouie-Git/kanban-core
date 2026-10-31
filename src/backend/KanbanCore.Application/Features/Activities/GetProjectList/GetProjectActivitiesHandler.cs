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
        Guid projectId, PaginationRequest pagination, CancellationToken ct)
    {
        PaginationValidator.Validate(pagination);
        if (projectId == Guid.Empty)
            throw new ArgumentException("Project ID is required.", nameof(projectId));

        await BoardAccessChecks.EnsureCanReadProjectAsync(
            projects, projectId, currentUser.UserId, "Project not found.", ct);

        return await activities.GetProjectPageAsync(projectId, pagination.Page, pagination.PageSize, ct);
    }
}
