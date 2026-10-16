using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Application.Features.Tasks;

public sealed record BoardTasksChanged(Guid ProjectId, Guid BoardId, Guid TaskId, string Reason) : IBoardChangeNotification;

public static class BoardTaskChangeReasons
{
    public const string Created = "created";
    public const string Updated = "updated";
    public const string Reactivated = "reactivated";
    public const string Deactivated = "deactivated";
    public const string Deleted = "deleted";
    public const string Moved = "moved";
}
