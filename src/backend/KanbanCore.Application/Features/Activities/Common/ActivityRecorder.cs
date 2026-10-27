using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.Activities.Common;

public sealed class ActivityRecorder(IActivityRepository repository, TimeProvider clock) : IActivityRecorder
{
    public void Record(RecordActivityRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Entity);
        var classification = ActivityEventRules.Classify(request.EventType);
        var changes = new List<ActivityFieldChange>();

        foreach (var change in request.FieldChanges ?? []) {
            ArgumentNullException.ThrowIfNull(change);
            // Fail closed: arbitrary metadata and authentication fields are never recorded.
            if (!IsRelevantField(request.EventType, classification, change.FieldName) || change.OldValue == change.NewValue)
                continue;

            changes.Add(
                new ActivityFieldChange(
                    change.FieldName, 
                    change.OldValue,
                    change.NewValue,
                    change.OldValueLabel, 
                    change.NewValueLabel)
                );
        }

        var entity = request.Entity;
        // Account snapshots carry only the stable subject ID, never authentication data or names.
        if (classification.EntityType == ActivityEntityType.UserAccount)
            entity = new ActivityEntitySnapshot(entity.Id);

        var activity = new Activity(
            request.EventType, 
            entity, 
            request.ActorUserId, 
            clock.GetUtcNow().UtcDateTime,
            request.Project, 
            request.Board, 
            request.Task, 
            changes, 
            id: request.ActivityId);

        repository.Add(activity);
    }

    public Task<bool> IsRecordedAsync(Guid activityId, CancellationToken ct)
        => repository.ExistsAsync(activityId, ct);

    private static bool IsRelevantField(ActivityEventType eventType, ActivityEventClassification classification, string fieldName)
    {
        // All active-state events record the same field, regardless of the affected entity.
        if (classification.Action == ActivityAction.Activated ||
            classification.Action == ActivityAction.Deactivated ||
            classification.Action == ActivityAction.Restored) {
            return fieldName == "IsActive";
        }

        switch (classification.EntityType) {
            case ActivityEntityType.UserAccount:
                return IsUserAccountField(eventType, fieldName);
            case ActivityEntityType.Project:
                return IsProjectField(eventType, fieldName);
            case ActivityEntityType.Board:
                return IsBoardField(eventType, fieldName);
            case ActivityEntityType.Column:
                return IsColumnField(eventType, fieldName);
            case ActivityEntityType.Status:
                return IsStatusField(eventType, fieldName);
            case ActivityEntityType.Task:
                return IsTaskField(eventType, fieldName);
            case ActivityEntityType.TaskComment:
            case ActivityEntityType.TaskReply:
                return IsTaskCommentField(eventType, fieldName);
            case ActivityEntityType.ProjectMember:
                return IsProjectMemberField(eventType, fieldName);
            default:
                return false;
        }
    }

    private static bool IsUserAccountField(ActivityEventType eventType, string fieldName)
    {
        switch (eventType) {
            case ActivityEventType.UserAccountProfileUpdated:
                return fieldName == "DisplayName" || fieldName == "UserName" || fieldName == "Email";
            case ActivityEventType.UserAccountEmailVerified:
                return fieldName == "EmailConfirmed";
            default:
                return false;
        }
    }

    private static bool IsProjectField(ActivityEventType eventType, string fieldName)
    {
        if (eventType != ActivityEventType.ProjectCreated && eventType != ActivityEventType.ProjectUpdated)
            return false;

        return fieldName == "Name" ||
            fieldName == "Description" ||
            fieldName == "StartDate" ||
            fieldName == "EndDate" ||
            fieldName == "OwnerUserId";
    }

    private static bool IsBoardField(ActivityEventType eventType, string fieldName)
    {
        if (eventType != ActivityEventType.BoardCreated && eventType != ActivityEventType.BoardUpdated)
            return false;

        return fieldName == "Name" ||
            fieldName == "Description" ||
            fieldName == "StartDate" ||
            fieldName == "EndDate";
    }

    private static bool IsColumnField(ActivityEventType eventType, string fieldName)
    {
        switch (eventType) {
            case ActivityEventType.ColumnCreated:
            case ActivityEventType.ColumnUpdated:
                return fieldName == "Name";
            case ActivityEventType.ColumnReordered:
                return fieldName == "Order";
            default:
                return false;
        }
    }

    private static bool IsStatusField(ActivityEventType eventType, string fieldName)
    {
        switch (eventType) {
            case ActivityEventType.StatusCreated:
            case ActivityEventType.StatusUpdated:
                return fieldName == "Name" || fieldName == "Outcome";
            case ActivityEventType.StatusReordered:
                return fieldName == "Order";
            default:
                return false;
        }
    }

    private static bool IsTaskField(ActivityEventType eventType, string fieldName)
    {
        switch (eventType) {
            case ActivityEventType.TaskCreated:
            case ActivityEventType.TaskUpdated:
                return fieldName == "Title" ||
                    fieldName == "Description" ||
                    fieldName == "ColumnId" ||
                    fieldName == "StatusId" ||
                    fieldName == "AssigneeUserId" ||
                    fieldName == "DueDate";

            case ActivityEventType.TaskStatusChanged:
                return fieldName == "StatusId";

            case ActivityEventType.TaskAssigneeChanged:
                return fieldName == "AssigneeUserId";

            case ActivityEventType.TaskDueDateChanged:
                return fieldName == "DueDate";

            case ActivityEventType.TaskMoved:
                return fieldName == "ColumnId" || fieldName == "Order";

            case ActivityEventType.TaskReordered:
                return fieldName == "Order";
            default:
                return false;
        }
    }

    private static bool IsTaskCommentField(ActivityEventType eventType, string fieldName)
    {
        switch (eventType) {
            case ActivityEventType.TaskCommentCreated:
            case ActivityEventType.TaskCommentUpdated:
            case ActivityEventType.TaskReplyCreated:
            case ActivityEventType.TaskReplyUpdated:
                return fieldName == "Content";
            default:
                return false;
        }
    }

    private static bool IsProjectMemberField(ActivityEventType eventType, string fieldName)
    {
        switch (eventType) {
            case ActivityEventType.MembershipAdded:
            case ActivityEventType.MembershipRoleChanged:
                return fieldName == "ProjectRole";

            default:
                return false;
        }
    }
}
