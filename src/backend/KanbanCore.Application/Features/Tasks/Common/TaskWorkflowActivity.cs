using System.Globalization;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.Tasks.Common;

public static class TaskWorkflowActivity
{
    public static bool Record(
        IActivityRecorder recorder,
        TaskWorkflowState previous,
        TaskWorkflowState current,
        string? actorUserId,
        Guid activityId,
        IReadOnlyList<ActivityFieldChangeRequest>? detailChanges = null)
    {
        var moved = previous.ColumnId != current.ColumnId;
        var statusChanged = previous.StatusId != current.StatusId || previous.Outcome != current.Outcome;
        if (!moved && !statusChanged)
            return false;

        var changes = new List<ActivityFieldChangeRequest>(detailChanges ?? []);
        AddChange(
            changes,
            ActivityFieldNames.Task.ColumnId,
            previous.ColumnId.ToString(),
            current.ColumnId.ToString(),
            previous.ColumnName,
            current.ColumnName);
        AddChange(
            changes,
            ActivityFieldNames.Task.StatusId,
            previous.StatusId.ToString(),
            current.StatusId.ToString(),
            previous.StatusName,
            current.StatusName);
        AddChange(
            changes,
            ActivityFieldNames.Task.Outcome,
            previous.Outcome.ToString(),
            current.Outcome.ToString(),
            previous.StatusName,
            current.StatusName);
        AddChange(
            changes,
            ActivityFieldNames.Task.FinishedAt,
            Format(previous.FinishedAt),
            Format(current.FinishedAt));
        AddChange(
            changes,
            ActivityFieldNames.Task.BoardFinishedAt,
            Format(previous.BoardFinishedAt),
            Format(current.BoardFinishedAt));

        var task = new ActivityEntitySnapshot(current.TaskId.ToString(), current.Title);

        recorder.Record(
            new RecordActivityRequest(
                moved ? ActivityEventType.TaskMoved : ActivityEventType.TaskStatusChanged,
                task, 
                actorUserId,
                Project: new(current.ProjectId.ToString(), current.ProjectName),
                Board: new(current.BoardId.ToString(), current.BoardName),
                Task: task, 
                FieldChanges: changes, 
                ActivityId: activityId));

        return true;
    }

    private static void AddChange(
        List<ActivityFieldChangeRequest> changes,
        string fieldName,
        string? oldValue,
        string? newValue,
        string? oldValueLabel = null,
        string? newValueLabel = null)
    {
        if (oldValue != newValue)
            changes.Add(new(fieldName, oldValue, newValue, oldValueLabel, newValueLabel));
    }

    private static string? Format(DateTime? value) => value?.ToString("O", CultureInfo.InvariantCulture);
}
