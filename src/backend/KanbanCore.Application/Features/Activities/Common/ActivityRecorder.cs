using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Constants;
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
            return fieldName == ActivityFieldNames.Common.IsActive;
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
                return fieldName == ActivityFieldNames.UserAccount.DisplayName ||
                    fieldName == ActivityFieldNames.UserAccount.UserName ||
                    fieldName == ActivityFieldNames.UserAccount.Email;
            case ActivityEventType.UserAccountEmailVerified:
                return fieldName == ActivityFieldNames.UserAccount.EmailConfirmed;
            default:
                return false;
        }
    }

    private static bool IsProjectField(ActivityEventType eventType, string fieldName)
    {
        if (eventType == ActivityEventType.ProjectOwnershipTransferred)
            return fieldName == ActivityFieldNames.Project.OwnerUserId;

        if (eventType != ActivityEventType.ProjectCreated && eventType != ActivityEventType.ProjectUpdated)
            return false;

        return fieldName == ActivityFieldNames.Project.Name ||
            fieldName == ActivityFieldNames.Project.Description ||
            fieldName == ActivityFieldNames.Project.StartDate ||
            fieldName == ActivityFieldNames.Project.EndDate ||
            fieldName == ActivityFieldNames.Project.OwnerUserId;
    }

    private static bool IsBoardField(ActivityEventType eventType, string fieldName)
    {
        if (eventType != ActivityEventType.BoardCreated && eventType != ActivityEventType.BoardUpdated)
            return false;

        return fieldName == ActivityFieldNames.Board.Name ||
            fieldName == ActivityFieldNames.Board.Description ||
            fieldName == ActivityFieldNames.Board.StartDate ||
            fieldName == ActivityFieldNames.Board.EndDate;
    }

    private static bool IsColumnField(ActivityEventType eventType, string fieldName)
    {
        switch (eventType) {
            case ActivityEventType.ColumnCreated:
            case ActivityEventType.ColumnUpdated:
                return fieldName == ActivityFieldNames.Column.Name;
            case ActivityEventType.ColumnReordered:
                return fieldName == ActivityFieldNames.Column.Order ||
                    fieldName == ActivityFieldNames.Column.ColumnOrder;
            default:
                return false;
        }
    }

    private static bool IsStatusField(ActivityEventType eventType, string fieldName)
    {
        switch (eventType) {
            case ActivityEventType.StatusCreated:
                return fieldName == ActivityFieldNames.Status.Name ||
                    fieldName == ActivityFieldNames.Status.Outcome ||
                    fieldName == ActivityFieldNames.Status.Order;
            case ActivityEventType.StatusUpdated:
                return fieldName == ActivityFieldNames.Status.Name || fieldName == ActivityFieldNames.Status.Outcome;
            case ActivityEventType.StatusReordered:
                return fieldName == ActivityFieldNames.Status.Order ||
                    fieldName == ActivityFieldNames.Status.StatusOrder;
            default:
                return false;
        }
    }

    private static bool IsTaskField(ActivityEventType eventType, string fieldName)
    {
        switch (eventType) {
            case ActivityEventType.TaskCreated:
            case ActivityEventType.TaskUpdated:
                return fieldName == ActivityFieldNames.Task.Title ||
                    fieldName == ActivityFieldNames.Task.Description ||
                    fieldName == ActivityFieldNames.Task.ColumnId ||
                    fieldName == ActivityFieldNames.Task.StatusId ||
                    fieldName == ActivityFieldNames.Task.AssigneeUserId ||
                    fieldName == ActivityFieldNames.Task.DueDate;

            case ActivityEventType.TaskStatusChanged:
                return fieldName is ActivityFieldNames.Task.StatusId or 
                    ActivityFieldNames.Task.Outcome or
                    ActivityFieldNames.Task.FinishedAt or 
                    ActivityFieldNames.Task.BoardFinishedAt or
                    ActivityFieldNames.Task.Title or 
                    ActivityFieldNames.Task.Description or
                    ActivityFieldNames.Task.AssigneeUserId or 
                    ActivityFieldNames.Task.DueDate;

            case ActivityEventType.TaskAssigneeChanged:
                return fieldName == ActivityFieldNames.Task.AssigneeUserId;

            case ActivityEventType.TaskDueDateChanged:
                return fieldName == ActivityFieldNames.Task.DueDate;

            case ActivityEventType.TaskMoved:
                return fieldName is ActivityFieldNames.Task.ColumnId or ActivityFieldNames.Task.Order or
                    ActivityFieldNames.Task.StatusId or ActivityFieldNames.Task.Outcome or
                    ActivityFieldNames.Task.FinishedAt or ActivityFieldNames.Task.BoardFinishedAt;

            case ActivityEventType.TaskReordered:
                return fieldName == ActivityFieldNames.Task.Order;
            default:
                return false;
        }
    }

    private static bool IsTaskCommentField(ActivityEventType eventType, string fieldName)
    {
        switch (eventType) {
            case ActivityEventType.TaskCommentCreated:
            case ActivityEventType.TaskCommentUpdated:
                return fieldName == ActivityFieldNames.TaskComment.Content;
            case ActivityEventType.TaskReplyCreated:
            case ActivityEventType.TaskReplyUpdated:
                return fieldName == ActivityFieldNames.TaskReply.Content;
            default:
                return false;
        }
    }

    private static bool IsProjectMemberField(ActivityEventType eventType, string fieldName)
    {
        switch (eventType) {
            case ActivityEventType.MembershipAdded:
            case ActivityEventType.MembershipRemoved:
            case ActivityEventType.MembershipRoleChanged:
                return fieldName == ActivityFieldNames.ProjectMember.ProjectRole;

            default:
                return false;
        }
    }
}
