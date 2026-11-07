using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Tasks.Position;

public sealed record TaskPositionContext(TaskItem Task, bool? IsTargetColumnActive);
