using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Boards.Common
{
    internal static class BoardAccessChecks
    {
        public static void EnsureActiveOwnedProject([NotNull] Project? project)
        {
            if (project is null)
                throw new NotFoundException("Project not found.");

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
            if (!projectStatus.IsActive) {
                var isOwner = await projects.IsProjectOwnerAsync(projectId, userId, ct);
                if (!isOwner)
                    throw new ConflictException("Project is inactive.");
            }
        }

        public static async Task<(bool Exists, bool IsActive)> GetAccessibleProjectStatusAsync(
            IProjectRepository projects,
            Guid projectId,
            string userId,
            string notFoundMessage,
            CancellationToken ct)
        {
            var canAccessProject = await projects.CanAccessProjectAsync(projectId, userId, ct);
            if (!canAccessProject)
                throw new NotFoundException(notFoundMessage);

            var projectStatus = await projects.GetProjectStatusAsync(projectId, ct);
            if (!projectStatus.Exists)
                throw new NotFoundException(notFoundMessage);

            return projectStatus;
        }
    }
}
