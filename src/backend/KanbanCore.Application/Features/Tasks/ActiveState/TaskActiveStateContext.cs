using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Tasks.ActiveState;

public sealed record TaskActiveStateContext(TaskItem Task, bool IsColumnInactive, bool IsStatusInactive);
