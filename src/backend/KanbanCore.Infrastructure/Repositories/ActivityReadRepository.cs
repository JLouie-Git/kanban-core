using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Repositories;

public sealed class ActivityReadRepository(KanbanDbContext db, AppDbContext identity) : IActivityReadRepository
{
    public Task<PagedResponse<ActivityResponse>> GetProjectPageAsync(
        Guid projectId, int page, int pageSize, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        return GetPageAsync(db.Activities.Where(activity => activity.ProjectId == projectId), page, pageSize, ct, filters);
    }

    public Task<PagedResponse<ActivityResponse>> GetBoardPageAsync(
        Guid projectId, Guid boardId, int page, int pageSize, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        return GetPageAsync(db.Activities.Where(activity => activity.ProjectId == projectId && activity.BoardId == boardId),
            page, pageSize, ct, filters);
    }

    public Task<PagedResponse<ActivityResponse>> GetTaskPageAsync(
        Guid boardId, Guid taskId, int page, int pageSize, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        return GetPageAsync(db.Activities.Where(activity => activity.BoardId == boardId && activity.TaskId == taskId),
            page, pageSize, ct, filters);
    }

    private async Task<PagedResponse<ActivityResponse>> GetPageAsync(
        IQueryable<Activity> source, int page, int pageSize, CancellationToken ct, ActivityFilterRequest? filters = null)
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

        var totalCount = await query.CountAsync(ct);
        var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);
        var offset = (long)(page - 1) * pageSize;
        if (offset >= totalCount)
            return new([], page, pageSize, totalCount, totalPages);

        var activities = await query.OrderByDescending(activity => activity.OccurredAt)
            .ThenByDescending(activity => activity.Id)
            .Skip((int)offset).Take(pageSize).ToListAsync(ct);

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
            var profiles = await identity.Users.AsNoTracking().Where(user => userIds.Contains(user.Id))
                .Select(user => new { user.Id, user.DisplayName, user.UserName }).ToListAsync(ct);
            foreach (var profile in profiles) {
                var name = profile.DisplayName;
                if (string.IsNullOrWhiteSpace(name))
                    name = profile.UserName;

                if (string.IsNullOrWhiteSpace(name))
                    name = profile.Id;

                users.Add(profile.Id, new(profile.Id, name));
            }
        }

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

        return new(items, page, pageSize, totalCount, totalPages);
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
