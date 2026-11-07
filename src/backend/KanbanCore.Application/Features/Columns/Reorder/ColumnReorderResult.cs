namespace KanbanCore.Application.Features.Columns.Reorder;

public sealed record ColumnOrderSnapshot(Guid Id, string Name, int Order);

public sealed record ColumnReorderResult(
    int PreviousOrder,
    int NewOrder,
    IReadOnlyList<ColumnOrderSnapshot> PreviousColumns,
    IReadOnlyList<ColumnOrderSnapshot> NewColumns);
