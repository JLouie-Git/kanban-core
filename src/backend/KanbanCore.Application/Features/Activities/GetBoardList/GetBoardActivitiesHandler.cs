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
        Guid projectId, Guid boardId, PaginationRequest pagination, CancellationToken ct)
    {
        PaginationValidator.Validate(pagination);
        if (projectId == Guid.Empty)
            throw new ArgumentException("Project ID is required.", nameof(projectId));

        if (boardId == Guid.Empty)
            throw new ArgumentException("Board ID is required.", nameof(boardId));

        await BoardAccessChecks.EnsureCanReadProjectAsync(
            projects, projectId, currentUser.UserId, "Board not found.", ct);
        var board = await boards.GetBoardDetailsForUserAsync(projectId, boardId, currentUser.UserId, ct);
        if (board is null)
            throw new NotFoundException("Board not found.");

        return await activities.GetBoardPageAsync(projectId, boardId, pagination.Page, pagination.PageSize, ct);
    }
}
