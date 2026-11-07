using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Tasks.Update;

public sealed record TaskUpdateContext(
    TaskItem Task,
    bool IsColumnInactive,
    bool? IsStatusActive,
    bool TitleExists,
    bool IsAssigneeMember);
