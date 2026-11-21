using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.TaskComments.Common;

internal static class TaskCommentActivity
{
    public static RecordActivityRequest Create(
        TaskItem task,
        TaskComment comment,
        ActivityEventType commentEvent,
        ActivityEventType replyEvent,
        Guid activityId)
        => new(comment.ParentCommentId.HasValue ? replyEvent : commentEvent,
            new ActivityEntitySnapshot(comment.Id.ToString()),
            comment.AuthorUserId,
            Project: new ActivityEntitySnapshot(task.Board.ProjectId.ToString(), task.Board.Project.Name),
            Board: new ActivityEntitySnapshot(task.BoardId.ToString(), task.Board.Name),
            Task: new ActivityEntitySnapshot(task.Id.ToString(), task.Title),
            ParentCommentId: comment.ParentCommentId,
            ActivityId: activityId);
}
