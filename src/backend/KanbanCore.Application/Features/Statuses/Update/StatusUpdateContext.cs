using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Statuses.Update;

public sealed record StatusUpdateContext(Status Status, bool NameExists);
