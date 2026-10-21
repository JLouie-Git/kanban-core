using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;

namespace KanbanCore.Application.Features.Admin.Common
{
    internal static class AdminAccessChecks
    {
        public static async Task EnsureActiveAdminAsync(IUserService users, string userId, CancellationToken ct)
        {
            if (!await users.IsActiveUserAsync(userId, ct) ||
                !await users.IsAdminAsync(userId, ct))
                throw new ForbiddenException("Unauthorized access.");
        }
    }
}
