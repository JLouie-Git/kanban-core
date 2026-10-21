using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Projects.Common
{
    internal static class ProjectAccessChecks
    {
        public static void EnsureProjectExists([NotNull] Project? project)
        {
            if (project is null)
                throw new NotFoundException("Project not found.");
        }
    }
}
