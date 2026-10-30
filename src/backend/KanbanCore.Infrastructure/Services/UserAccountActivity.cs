using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.AccountActivities.Common;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Services;

// Stage dedicated account records in the context that owns account transactions.
internal static class UserAccountActivity
{
    public static Guid Record(
        AppDbContext db,
        ActivityEventType eventType,
        string userId,
        string? actorUserId,
        IReadOnlyCollection<ActivityFieldChangeRequest>? changes = null)
    {
        var activityId = Guid.NewGuid();
        var recorder = new AccountActivityRecorder(new AccountActivityRepository(db), TimeProvider.System);
        recorder.Record(new(eventType, userId, actorUserId, FieldChanges: changes, ActivityId: activityId));
        return activityId;
    }

    public static async Task<IdentityResult> ExecuteIdentityChangeAsync(
        AppDbContext db,
        ActivityEventType eventType,
        string userId,
        Func<Task<IdentityResult>> operation,
        IReadOnlyCollection<ActivityFieldChangeRequest>? changes = null)
    {
        // Identity saves the user internally. Stage history first so that save persists both together.
        var activityId = Record(db, eventType, userId, userId, changes);
        try {
            var result = await operation();
            // Identity can reject validation without calling SaveChanges.
            if (!result.Succeeded)
                DiscardStagedActivity(db, activityId);

            return result;
        } catch {
            DiscardStagedActivity(db, activityId);
            throw;
        }
    }

    private static void DiscardStagedActivity(AppDbContext db, Guid activityId)
    {
        var activity = db.AccountActivities.Local.SingleOrDefault(activity => activity.Id == activityId);
        if (activity is not null)
            db.Entry(activity).State = EntityState.Detached;
    }
}
