using KanbanCore.Application.Features.AccountActivities.GetList;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Repositories;

public sealed class AccountActivityReadRepository : IAccountActivityReadRepository
{
    private readonly AppDbContext _identity;

    public AccountActivityReadRepository(AppDbContext identity)
    {
        _identity = identity;
    }

    public async Task<AccountActivityPageResponse> GetPageAsync(
        string userId, int pageSize, string? cursor, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        // Identity IDs are strings; the account binding supplements the project cursor's GUID resource key.
        var position = ActivityCursor.Decode(cursor, ActivityCursor.AccountScope, null, Guid.Empty, filters, userId);
        var query = _identity.AccountActivities.AsNoTracking().Where(activity => activity.UserId == userId);
        query = ApplyFilters(query, filters);

        if (position is not null) {
            // PostgreSQL can seek on the account/timestamp/ID index, including timestamp ties.
            query = query.Where(activity => EF.Functions.LessThan(
                ValueTuple.Create(activity.OccurredAt, activity.Id),
                ValueTuple.Create(position.OccurredAt, position.Id)));
        }

        var activities = await query.OrderByDescending(activity => activity.OccurredAt)
            .ThenByDescending(activity => activity.Id).Take(pageSize + 1).ToListAsync(ct);

        string? nextCursor = null;
        var hasMore = activities.Count > pageSize;
        if (hasMore) {
            activities.RemoveAt(pageSize);
            var last = activities[^1];
            nextCursor = new ActivityCursor(ActivityCursor.AccountScope, null, Guid.Empty,
                filters ?? new(), last.OccurredAt, last.Id, AccountUserId: userId).Encode();
        }

        var actors = await LoadActorsAsync(activities, ct);
        return new(MapActivities(activities, actors), hasMore, nextCursor);
    }

    private static IQueryable<AccountActivity> ApplyFilters(
        IQueryable<AccountActivity> query, ActivityFilterRequest? filters)
    {
        if (filters?.ActorUserId is not null)
            query = query.Where(activity => activity.ActorUserId == filters.ActorUserId);

        if (filters?.SystemOnly == true)
            query = query.Where(activity => activity.ActorUserId == null);

        if (filters?.EventType is not null)
            query = query.Where(activity => activity.EventType == filters.EventType.Value);

        if (filters?.StartAt is not null) {
            var startAt = filters.StartAt.Value.UtcDateTime;
            query = query.Where(activity => activity.OccurredAt >= startAt);
        }

        if (filters?.EndAt is not null) {
            var endAt = filters.EndAt.Value.UtcDateTime;
            query = query.Where(activity => activity.OccurredAt < endAt);
        }

        return query;
    }

    private async Task<IReadOnlyDictionary<string, ActivityUserResponse>> LoadActorsAsync(
        IReadOnlyList<AccountActivity> activities, CancellationToken ct)
    {
        var actorIds = activities.Where(activity => activity.ActorUserId is not null)
            .Select(activity => activity.ActorUserId!).Distinct().ToArray();
        var actors = new Dictionary<string, ActivityUserResponse>(StringComparer.Ordinal);
        if (actorIds.Length == 0)
            return actors;

        var profiles = await _identity.Users
            .AsNoTracking()
            .Where(user => actorIds.Contains(user.Id))
            .Select(user => new { user.Id, user.DisplayName, user.UserName, user.Email })
            .ToListAsync(ct);

        foreach (var profile in profiles) {
            var name = profile.DisplayName;
            if (string.IsNullOrWhiteSpace(name))
                name = profile.UserName;

            if (string.IsNullOrWhiteSpace(name))
                name = profile.Email;

            if (string.IsNullOrWhiteSpace(name))
                name = "No Display Name";

            actors.Add(profile.Id, new(profile.Id, name, profile.Email));
        }

        return actors;
    }

    private static IReadOnlyList<AccountActivityResponse> MapActivities(
        IReadOnlyList<AccountActivity> activities, IReadOnlyDictionary<string, ActivityUserResponse> actors)
    {
        var items = new List<AccountActivityResponse>(activities.Count);
        foreach (var activity in activities) {
            ActivityUserResponse actor;
            if (activity.ActorUserId is null)
                actor = new(null, "System");
            else if (actors.TryGetValue(activity.ActorUserId, out var resolvedActor))
                actor = resolvedActor;
            else
                actor = new(activity.ActorUserId, "Deleted User");

            // Exclude email values and label-only changes from records written outside the recorder.
            var changes = activity.FieldChanges
                .Where(change => change.FieldName != ActivityFieldNames.UserAccount.Email &&
                    change.OldValue != change.NewValue &&
                    AccountActivity.AllowsField(activity.EventType, change.FieldName))
                .Select(change => new ActivityFieldChange(
                    change.FieldName, change.OldValue, change.NewValue)).ToArray();
            items.Add(new(activity.Id, activity.EventType, activity.Action, activity.UserId,
                activity.OccurredAt, changes, actor));
        }
        return items;
    }
}
