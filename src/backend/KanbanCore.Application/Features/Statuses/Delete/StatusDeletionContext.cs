using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Statuses.Delete;

public sealed record StatusDeletionContext(Status Status, bool HasTasks);
