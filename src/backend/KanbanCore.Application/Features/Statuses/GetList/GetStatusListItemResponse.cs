using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Statuses.GetList
{
    public sealed record GetStatusListItemResponse(
        Guid Id,
        Guid BoardId,
        string Name,
        uint Version,
        bool IsActive = true,
        StatusOutcome Outcome = StatusOutcome.None);
}
