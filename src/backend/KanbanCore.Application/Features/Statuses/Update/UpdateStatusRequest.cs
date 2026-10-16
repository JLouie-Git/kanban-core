using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Statuses.Update
{
    public sealed record UpdateStatusRequest(
        string Name,
        uint Version,
        StatusOutcome? Outcome = null
    );
}
