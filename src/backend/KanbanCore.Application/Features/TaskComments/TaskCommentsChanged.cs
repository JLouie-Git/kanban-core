using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Application.Features.TaskComments;

public sealed record TaskCommentsChanged(Guid ProjectId, Guid BoardId, Guid TaskId, string Reason) : IBoardChangeNotification;

public static class TaskCommentChangeReasons
{
    public const string Created = "created";
    public const string Updated = "updated";
    public const string Deleted = "deleted";
}
