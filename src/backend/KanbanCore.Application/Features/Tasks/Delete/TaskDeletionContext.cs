using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Tasks.Delete;

public sealed record TaskDeletionContext(
    TaskItem Task,
    bool HasComments,
    bool HasSignificantActivity);
