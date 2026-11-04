using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Common.Exceptions;

namespace KanbanCore.Application.Features.Projects.Common
{
    internal static class ProjectAccessChecks
    {
        private const string NotFoundMessage = "Project not found.";

        public static void EnsureProjectExists<T>([NotNull] T? project)
        {
            if (project is null)
                throw new NotFoundException(NotFoundMessage);
        }

        public static void EnsureProjectExists(bool exists)
        {
            if (!exists)
                throw new NotFoundException(NotFoundMessage);
        }

        public static void EnsureOwnedProject([NotNull] ProjectAccessReadModel? project)
        {
            if (project is null || !project.IsOwner)
                throw new NotFoundException(NotFoundMessage);
        }
    }
}
