using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Projects.Update
{
    public sealed class UpdateProjectHandler
    {
        private readonly IProjectRepository _repository;
        private readonly ICurrentUser _currentUser;

        public UpdateProjectHandler(IProjectRepository repository, ICurrentUser currentUser)
        {
            _repository = repository;
            _currentUser = currentUser;
        }

        public async Task<UpdateProjectResponse> HandleAsync(Guid projectId, UpdateProjectRequest request, CancellationToken ct)
        {
            var userId = _currentUser.UserId;

            var project = await _repository.GetByIdForOwnedProjectAsync(projectId, userId, ct);
            if (project == null)
                throw new NotFoundException("Project not found.");

            _repository.SetOriginalXmin(project, request.Version);

            project.UpdateInfo(request.Name.Trim(), request.Description.Trim(), request.StartDate, request.EndDate);

            await _repository.SaveChangesAsync(ct);

            return new UpdateProjectResponse(project.Name, project.Description, project.StartDate, project.EndDate, project.Version);
        }
    }
}
