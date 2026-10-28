using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.Tasks.Common;

internal static class TaskActivity
{
    public static RecordActivityRequest Create(
        TaskItem task,
        Board board,
        ActivityEventType eventType,
        string? actorUserId,
        Guid activityId,
        IReadOnlyCollection<ActivityFieldChangeRequest>? changes = null)
        => Create(
            new ActivityEntitySnapshot(task.Id.ToString(), task.Title),
            new ActivityEntitySnapshot(board.ProjectId.ToString(), board.Project.Name),
            new ActivityEntitySnapshot(board.Id.ToString(), board.Name),
            eventType, actorUserId, activityId, changes);

    public static RecordActivityRequest Create(
        TaskWorkflowState state,
        ActivityEventType eventType,
        string? actorUserId,
        Guid activityId,
        IReadOnlyCollection<ActivityFieldChangeRequest>? changes = null)
        => Create(
            new ActivityEntitySnapshot(state.TaskId.ToString(), state.Title),
            new ActivityEntitySnapshot(state.ProjectId.ToString(), state.ProjectName),
            new ActivityEntitySnapshot(state.BoardId.ToString(), state.BoardName),
            eventType, actorUserId, activityId, changes);

    private static RecordActivityRequest Create(
        ActivityEntitySnapshot task,
        ActivityEntitySnapshot project,
        ActivityEntitySnapshot board,
        ActivityEventType eventType,
        string? actorUserId,
        Guid activityId,
        IReadOnlyCollection<ActivityFieldChangeRequest>? changes)
        => new(eventType,
            task,
            actorUserId,
            Project: project,
            Board: board,
            Task: task,
            FieldChanges: changes,
            ActivityId: activityId);
}
