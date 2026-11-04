using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Columns.Delete;

public sealed record ColumnDeletionContext(Column Column, bool HasTasks);
