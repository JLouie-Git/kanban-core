using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Application.Features.Columns;

public sealed record BoardColumnsChanged(Guid ProjectId, Guid BoardId, string Reason) : IBoardChangeNotification;

public static class BoardColumnChangeReasons
{
    public const string Created = "created";
    public const string Updated = "updated";
    public const string Deleted = "deleted";
    public const string Restored = "restored";
    public const string Reordered = "reordered";
}
