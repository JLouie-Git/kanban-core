using KanbanCore.Application.Features.AccountActivities.GetList;
using KanbanCore.Application.Features.Activities.Common;

namespace KanbanCore.Application.Persistence;

public interface IAccountActivityReadRepository
{
    Task<AccountActivityPageResponse> GetPageAsync(
        string userId, int pageSize, string? cursor, CancellationToken ct, ActivityFilterRequest? filters = null);
}
