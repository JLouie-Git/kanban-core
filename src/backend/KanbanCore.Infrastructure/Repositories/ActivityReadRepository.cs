using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Repositories;

public sealed class ActivityReadRepository : IActivityReadRepository
{
    private readonly KanbanDbContext _db;
    private readonly AppDbContext _identity;

    public ActivityReadRepository(KanbanDbContext db, AppDbContext identity)
    {
        _db = db;
        _identity = identity;
    }

    public Task<ActivityPageResponse> GetProjectPageAsync(
        Guid projectId, int pageSize, string? cursor, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        return GetPageAsync(_db.Activities.Where(activity => activity.ProjectId == projectId),
            pageSize, cursor, ct, filters, ActivityCursor.ProjectScope, null, projectId);
    }

    public Task<ActivityPageResponse> GetBoardPageAsync(
        Guid projectId, Guid boardId, int pageSize, string? cursor, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        return GetPageAsync(_db.Activities.Where(activity => activity.ProjectId == projectId && activity.BoardId == boardId),
            pageSize, cursor, ct, filters, ActivityCursor.BoardScope, projectId, boardId);
    }

    public Task<ActivityPageResponse> GetTaskPageAsync(
        Guid boardId, Guid taskId, int pageSize, string? cursor, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        return GetPageAsync(_db.Activities.Where(activity => activity.BoardId == boardId && activity.TaskId == taskId),
            pageSize, cursor, ct, filters, ActivityCursor.TaskScope, boardId, taskId);
    }

    private async Task<ActivityPageResponse> GetPageAsync(
        IQueryable<Activity> source, int pageSize, string? cursor, CancellationToken ct, ActivityFilterRequest? filters,
        string scope, Guid? parentId, Guid resourceId)
    {
        var position = ActivityCursor.Decode(cursor, scope, parentId, resourceId, filters);
        var query = ApplyFilters(source, filters);

        if (position is not null) {
            // A row comparison lets PostgreSQL seek on the composite timestamp/ID index.
            query = query.Where(activity => EF.Functions.LessThan(
                ValueTuple.Create(activity.OccurredAt, activity.Id),
                ValueTuple.Create(position.OccurredAt, position.Id)));
        }

        var activities = await query.OrderByDescending(activity => activity.OccurredAt)
            .ThenByDescending(activity => activity.Id)
            .Take(pageSize + 1).ToListAsync(ct);
        var hasMore = activities.Count > pageSize;
        if (hasMore)
            activities.RemoveAt(pageSize);

        string? nextCursor = null;
        if (hasMore) {
            var last = activities[^1];
            nextCursor = new ActivityCursor(scope, parentId, resourceId, filters ?? new(), last.OccurredAt, last.Id).Encode();
        }

        var users = await LoadUsersAsync(activities, ct);
        var items = MapActivities(activities, users);
        return new(items, hasMore, nextCursor);
    }

    private static IQueryable<Activity> ApplyFilters(IQueryable<Activity> source, ActivityFilterRequest? filters)
    {
        var query = source.AsNoTracking();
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

    private async Task<IReadOnlyDictionary<string, ActivityUserResponse>> LoadUsersAsync(
        IReadOnlyList<Activity> activities, CancellationToken ct)
    {
        var userIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var activity in activities) {
            if (activity.ActorUserId is not null)
                userIds.Add(activity.ActorUserId);
            if (activity.EntityType == ActivityEntityType.ProjectMember)
                userIds.Add(activity.EntityId);
            if (activity.EventType == ActivityEventType.ProjectOwnershipTransferred) {
                foreach (var change in activity.FieldChanges.Where(change => change.FieldName == ActivityFieldNames.Project.OwnerUserId)) {
                    if (change.OldValue is not null)
                        userIds.Add(change.OldValue);
                    if (change.NewValue is not null)
                        userIds.Add(change.NewValue);
                }
            }
        }

        var users = new Dictionary<string, ActivityUserResponse>(StringComparer.Ordinal);
        if (userIds.Count > 0) {
            // Resolve the whole page in one query, independently of membership and account active state.
            var profiles = await _identity.Users.AsNoTracking().Where(user => userIds.Contains(user.Id))
                .Select(user => new { user.Id, user.DisplayName, user.UserName, user.Email }).ToListAsync(ct);
            foreach (var profile in profiles) {
                var name = profile.DisplayName;
                if (string.IsNullOrWhiteSpace(name))
                    name = profile.UserName;
                if (string.IsNullOrWhiteSpace(name))
                    name = profile.Email;
                if (string.IsNullOrWhiteSpace(name))
                    name = "No Display Name";

                users.Add(profile.Id, new(profile.Id, name, profile.Email));
            }
        }

        return users;
    }

    private static IReadOnlyList<ActivityResponse> MapActivities(
        IReadOnlyList<Activity> activities, IReadOnlyDictionary<string, ActivityUserResponse> users)
    {
        var items = new List<ActivityResponse>(activities.Count);
        foreach (var activity in activities) {
            ActivityUserResponse? affectedMember = null;
            ActivityUserResponse? previousOwner = null;
            ActivityUserResponse? newOwner = null;

            if (activity.EntityType == ActivityEntityType.ProjectMember)
                affectedMember = ResolveUser(activity.EntityId, users);

            if (activity.EventType == ActivityEventType.ProjectOwnershipTransferred) {
                var ownership = activity.FieldChanges.SingleOrDefault(change => change.FieldName == ActivityFieldNames.Project.OwnerUserId);
                previousOwner = ResolveUser(ownership?.OldValue, users);
                newOwner = ResolveUser(ownership?.NewValue, users);
            }

            var actor = activity.ActorUserId is null
                ? new ActivityUserResponse(null, "System")
                : ResolveUser(activity.ActorUserId, users)!;

            items.Add(new(activity.Id, activity.EventType, activity.Action, activity.IsSignificantTaskActivity,
                activity.EntityType, activity.Entity, activity.OccurredAt, activity.Project, activity.Board,
                activity.Task, activity.ParentCommentId, activity.FieldChanges,
                actor, affectedMember, previousOwner, newOwner));
        }

        return items;
    }

    private static ActivityUserResponse? ResolveUser(string? userId, IReadOnlyDictionary<string, ActivityUserResponse> users)
    {
        if (userId is null)
            return null;

        if (users.TryGetValue(userId, out var user))
            return user;
        return new(userId, "Deleted User");
    }
}
