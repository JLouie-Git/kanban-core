using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.Domain.Constants;

namespace KanbanCore.Application.Features.AccountActivities.Common;

public sealed class AccountActivityRecorder(IAccountActivityRepository repository, TimeProvider clock)
{
    public void Record(RecordAccountActivityRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var changes = new List<ActivityFieldChange>();
        foreach (var change in request.FieldChanges ?? []) {
            ArgumentNullException.ThrowIfNull(change);

            // Email values are unnecessary for history. Keep legacy records readable, but never stage new values.
            if (change.FieldName == ActivityFieldNames.UserAccount.Email ||
                !AccountActivity.AllowsField(request.EventType, change.FieldName) || 
                change.OldValue == change.NewValue)
                continue;

            // Account history needs actual profile values only; labels are never retained.
            changes.Add(new(change.FieldName, change.OldValue, change.NewValue));
        }

        repository.Add(new AccountActivity(request.EventType, request.UserId, request.ActorUserId,
            clock.GetUtcNow().UtcDateTime, changes, request.ActivityId));
    }
}
