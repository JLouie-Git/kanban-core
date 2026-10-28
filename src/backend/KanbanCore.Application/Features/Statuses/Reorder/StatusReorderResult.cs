using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Statuses.Reorder;

public sealed record StatusOrderSnapshot(Guid Id, string Name, StatusOutcome Outcome, int Order);

public sealed record StatusReorderResult(
    int PreviousOrder,
    int NewOrder,
    IReadOnlyList<StatusOrderSnapshot> PreviousStatuses,
    IReadOnlyList<StatusOrderSnapshot> NewStatuses);
