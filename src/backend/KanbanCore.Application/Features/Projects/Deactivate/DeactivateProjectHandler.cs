using KanbanCore.Application.Features.Projects.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Projects.Deactivate
{
    public sealed class DeactivateProjectHandler
    {
        private readonly IProjectRepository _repository;
        private readonly ICurrentUser _currentUSer;

        public DeactivateProjectHandler(IProjectRepository repository, ICurrentUser currentUSer)
        {
            _repository = repository;
            _currentUSer = currentUSer;
        }

        public async Task HandleAsync(Guid projectId, uint version, CancellationToken ct)
        {
            var userId = _currentUSer.UserId;

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var project = await _repository.GetByIdForOwnedProjectWithMembersAsync(projectId, userId, ct);

            ProjectAccessChecks.EnsureProjectExists(project);

            if (!project.IsActive)
                return;

            _repository.SetOriginalXmin(project, version);
            
            project.Deactivate();

            await _repository.SaveChangesAsync(ct);
        }
    }
}
