using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Application.Features.Projects.Common;

namespace KanbanCore.Application.Features.Boards.Common
{
    internal static class BoardAccessChecks
    {
        public static void EnsureBoardExists<T>([NotNull] T? board)
        {
            if (board is null)
                throw new NotFoundException("Board not found.");
        }

        public static void EnsureActiveOwnedProject([NotNull] Project? project)
        {
            ProjectAccessChecks.EnsureProjectExists(project);

            if (!project.IsActive)
                throw new ConflictException("Project is inactive.");
        }

        public static async Task EnsureCanReadProjectAsync(
            IProjectRepository projects,
            Guid projectId,
            string userId,
            string notFoundMessage,
            CancellationToken ct)
        {
            var projectStatus = await GetAccessibleProjectStatusAsync(projects, projectId, userId, notFoundMessage, ct);
            if (!projectStatus.IsActive && !projectStatus.IsOwner)
                throw new ConflictException("Project is inactive.");
        }

        public static async Task<ProjectAccessReadModel> GetAccessibleProjectStatusAsync(
            IProjectRepository projects,
            Guid projectId,
            string userId,
            string notFoundMessage,
            CancellationToken ct)
        {
            var projectStatus = await projects.GetProjectAccessAsync(projectId, userId, ct);
            if (projectStatus is null)
                throw new NotFoundException(notFoundMessage);

            return projectStatus;
        }
    }
}
