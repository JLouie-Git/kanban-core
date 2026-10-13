using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Boards.GetDrawerDetails
{
    public sealed record GetBoardDrawerDetailsResponse(
        Guid Id,
        string Name,
        string? Description,
        DateTime? StartDate,
        DateTime? EndDate,
        bool IsActive,
        BoardStatus Status,
        DateTime CreatedAt,
        DateTime UpdatedAt,
        uint Version,
        DateTime? CompletedAt = null
    );
}
