using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Common.Exceptions;

namespace KanbanCore.Application.Features.ProjectMembers.Common
{
    internal static class ProjectMemberAccessChecks
    {
        public static void EnsureActiveTargetUser([NotNull] ExistingUserStatusDto? user)
        {
            if (user is null)
                throw new NotFoundException("User not found.");

            if (!user.IsActive)
                throw new InvalidOperationException("Target user is inactive.");
        }
    }
}
