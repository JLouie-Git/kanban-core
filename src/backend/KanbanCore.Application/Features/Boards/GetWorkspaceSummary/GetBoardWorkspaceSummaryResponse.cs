using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Boards.GetWorkspaceSummary
{
    public sealed record GetBoardWorkspaceSummaryResponse(
        Guid Id,
        Guid ProjectId,
        string Name,
        bool IsActive,
        BoardStatus Status);
}
