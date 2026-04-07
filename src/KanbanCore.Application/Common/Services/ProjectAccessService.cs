using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Common.Services
{
    internal sealed class ProjectAccessService : IProjectAccessService
    {
        private readonly IProjectRepository _projectRepository;

        public ProjectAccessService(IProjectRepository projectRepository)
        {
            _projectRepository = projectRepository;
        }

        public async Task<Project> GetActiveOwnedProjectWithMembersAsync(
            Guid projectId,
            string requestorUserId,
            CancellationToken ct)
        {
            var project = await _projectRepository
                .GetByIdForOwnedProjectWithMembersAsync(projectId, requestorUserId, ct);

            if (project is null)
                throw new NotFoundException("Project not found.");

            // Intentionally validate project activity here without coupling child writes
            // to project-row concurrency. This avoids unrelated contention on Projects
            // at the cost of a narrow read-then-write race if the project is deactivated
            // between validation and commit.
            if (!project.IsActive)
                throw new InvalidOperationException("Cannot modify an inactive project.");

            return project;
        }
    }
}
