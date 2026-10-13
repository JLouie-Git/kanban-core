using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Boards.GetWorkspaceSummary
{
    public sealed record GetBoardWorkspaceSummaryResponse(
        Guid Id,
        Guid ProjectId,
        string Name,
        bool IsActive,
        bool IsOwner,
        bool IsActiveMember,
        bool IsProjectActive,
        BoardStatus Status,
        DateTime? CompletedAt = null);
}
