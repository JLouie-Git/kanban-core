using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.ProjectMembers.Common;

namespace KanbanCore.Application.Common.Validations;

internal static class UserAccessChecks
{
    public static void EnsureUserExists([NotNull] ExistingUserStatusDto? user)
    {
        if (user is null)
            throw new NotFoundException("User not found.");
    }
}
