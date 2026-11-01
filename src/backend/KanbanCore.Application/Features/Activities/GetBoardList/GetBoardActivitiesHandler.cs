using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Activities.GetBoardList;

public sealed class GetBoardActivitiesHandler(
    IActivityReadRepository activities, IBoardRepository boards, IProjectRepository projects, ICurrentUser currentUser)
{
    public async Task<PagedResponse<ActivityResponse>> HandleAsync(
        Guid projectId, Guid boardId, PaginationRequest pagination, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        PaginationValidator.Validate(pagination);
        ActivityFilterValidator.Validate(filters);
        ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

        ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");

        await BoardAccessChecks.EnsureCanReadProjectAsync(
            projects, projectId, currentUser.UserId, "Board not found.", ct);
        var board = await boards.GetBoardDetailsForUserAsync(projectId, boardId, currentUser.UserId, ct);
        if (board is null)
            throw new NotFoundException("Board not found.");

        return await activities.GetBoardPageAsync(projectId, boardId, pagination.Page, pagination.PageSize, ct, filters);
    }
}
