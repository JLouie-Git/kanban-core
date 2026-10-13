using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Boards.GetList
{
    public sealed record GetBoardListItemResponse(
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
