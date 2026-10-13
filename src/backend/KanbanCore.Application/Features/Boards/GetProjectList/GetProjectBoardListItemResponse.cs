using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Boards.GetProjectList
{
    public sealed record GetProjectBoardListItemResponse(
        Guid Id,
        string Name,
        DateTime? StartDate,
        DateTime? EndDate,
        BoardStatus Status,
        bool IsActive,
        int TaskCount,
        DateTime? CompletedAt = null
    );
}
