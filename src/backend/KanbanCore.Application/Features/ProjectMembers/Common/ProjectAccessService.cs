using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.ProjectMembers.Common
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

            if (!project.IsActive)
                throw new ConflictException("Project is inactive.");

            return project;
        }
    }
}
