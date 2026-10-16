namespace KanbanCore.Application.Features.Boards;

public sealed record BoardResourceChanged(
    Guid EventId,
    Guid BoardId,
    string ResourceType,
    Guid? ResourceId,
    string ChangeType,
    DateTimeOffset OccurredAt);
