using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Projects.Reactivate
{
    public sealed class ReactivateProjectHandler
    {
        private readonly IProjectRepository _repository;
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly ICurrentUser _currentUser;

        public ReactivateProjectHandler(
            IProjectRepository repository,
            IProjectMemberRepository projectMemberRepository,
            ICurrentUser currentUser)
        {
            _repository = repository;
            _projectMemberRepository = projectMemberRepository;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, uint version, CancellationToken ct)
        {
            var userId = _currentUser.UserId;

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var project = await _repository.GetByIdForOwnedProjectWithMembersAsync(projectId, userId, ct);

            if (project == null)
                throw new NotFoundException("Project not found.");

            if (project.IsActive)
                return;

            _repository.SetOriginalXmin(project, version);

            await _projectMemberRepository.ReactivateProjectWithMemberLimitAsync(
                project,
                Constants.MaxProjects,
                ct);
        }
    }
}
