using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Application.Features.Statuses;

public sealed record BoardStatusesChanged(Guid ProjectId, Guid BoardId, string Reason) : IBoardChangeNotification;

public static class BoardStatusChangeReasons
{
    public const string Created = "created";
    public const string Updated = "updated";
    public const string Reordered = "reordered";
    public const string Deactivated = "deactivated";
    public const string Reactivated = "reactivated";
    public const string Deleted = "deleted";
}
