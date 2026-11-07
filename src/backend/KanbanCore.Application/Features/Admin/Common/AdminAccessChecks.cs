using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;

namespace KanbanCore.Application.Features.Admin.Common
{
    internal static class AdminAccessChecks
    {
        public static async Task EnsureActiveAdminAsync(IUserService users, string userId, CancellationToken ct)
        {
            var user = await users.GetUserStatusAsync(userId, ct);
            if (user is null || !user.IsActive || !user.IsAdmin)
                throw new ForbiddenException("Unauthorized access.");
        }
    }
}
