using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Boards.GetDetails
{
    public sealed record GetBoardDetailsResponse(
        Guid Id,
        Guid ProjectId,
        string Name,
        string? Description,
        DateTime? StartDate,
        DateTime? EndDate,
        bool IsActive,
        BoardStatus Status,
        DateTime CreatedAt,
        DateTime UpdatedAt,
        DateTime? DeactivatedAt,
        uint Version,
        DateTime? CompletedAt = null
    );
}
