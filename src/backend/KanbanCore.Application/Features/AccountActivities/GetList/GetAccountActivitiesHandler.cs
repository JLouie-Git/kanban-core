using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.AccountActivities.GetList;

public sealed class GetAccountActivitiesHandler(
    IAccountActivityReadRepository activities, ICurrentUser currentUser, IUserService users)
{
    public Task<AccountActivityPageResponse> HandleMineAsync(
        ActivityPageRequest pagination, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        return GetPageAsync(currentUser.UserId, pagination, ct, filters);
    }

    public async Task<AccountActivityPageResponse> HandleAsAdminAsync(
        string userId, ActivityPageRequest pagination, CancellationToken ct, ActivityFilterRequest? filters = null)
    {
        // Check system authorization before looking up the target or processing its cursor.
        await AdminAccessChecks.EnsureActiveAdminAsync(users, currentUser.UserId, ct);

        if (string.IsNullOrWhiteSpace(userId))
            throw new InvalidInputException("User id is required.");

        var targetUserId = userId.Trim();
        if (!await users.UserExistsAsync(targetUserId, ct))
            throw new NotFoundException("User not found.");

        return await GetPageAsync(targetUserId, pagination, ct, filters);
    }

    private Task<AccountActivityPageResponse> GetPageAsync(
        string userId, ActivityPageRequest pagination, CancellationToken ct, ActivityFilterRequest? filters)
    {
        pagination.Validate();
        ActivityFilterValidator.Validate(filters);
        return activities.GetPageAsync(userId, pagination.PageSize, pagination.Cursor, ct, filters);
    }
}
