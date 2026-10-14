using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Statuses.Create
{
    public sealed record CreateStatusRequest(
        string Name,
        StatusOutcome Outcome = StatusOutcome.None
    );
}
