using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Columns.Update;

public sealed record ColumnUpdateContext(Column Column, bool NameExists);
