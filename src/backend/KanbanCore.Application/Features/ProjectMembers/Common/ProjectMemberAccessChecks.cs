using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Common.Validations;

namespace KanbanCore.Application.Features.ProjectMembers.Common
{
    internal static class ProjectMemberAccessChecks
    {
        public static void EnsureActiveTargetUser([NotNull] ExistingUserStatusDto? user)
        {
            UserAccessChecks.EnsureUserExists(user);

            if (!user.IsActive)
                throw new InvalidOperationException("Target user is inactive.");
        }
    }
}
