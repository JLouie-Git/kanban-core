using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.Domain.Constants;

namespace KanbanCore.Application.Features.AccountActivities.Common;

public sealed class AccountActivityRecorder
{
    private readonly IAccountActivityRepository _repository;
    private readonly TimeProvider _clock;

    public AccountActivityRecorder(IAccountActivityRepository repository, TimeProvider clock)
    {
        _repository = repository;
        _clock = clock;
    }

    public void Record(RecordAccountActivityRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var changes = new List<ActivityFieldChange>();
        foreach (var change in request.FieldChanges ?? []) {
            ArgumentNullException.ThrowIfNull(change);

            // Account history records the email change event without storing either address.
            if (change.FieldName == ActivityFieldNames.UserAccount.Email ||
                !AccountActivity.AllowsField(request.EventType, change.FieldName) || 
                change.OldValue == change.NewValue)
                continue;

            // Account history needs actual profile values only; labels are never retained.
            changes.Add(new(change.FieldName, change.OldValue, change.NewValue));
        }

        _repository.Add(new AccountActivity(request.EventType, request.UserId, request.ActorUserId,
            _clock.GetUtcNow().UtcDateTime, changes, request.ActivityId));
    }
}
