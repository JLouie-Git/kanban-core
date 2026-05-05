using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Projects.GetDetails
{
    public sealed class GetProjectDetailsHandler
    {
        private readonly IProjectRepository _repository;
        private readonly ICurrentUser _currentUser;

        public GetProjectDetailsHandler(IProjectRepository repository, ICurrentUser currentUser)
        {
            _repository = repository;
            _currentUser = currentUser;
        }

        public async Task<GetProjectDetailsResponse> HandleAsync(Guid projectId, CancellationToken ct)
        {
            var userId = _currentUser.UserId;

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var project = await _repository.GetProjectOverviewForUserAsync(projectId, userId, ct);

            if (project is null)
                throw new NotFoundException("Project not found.");

            return new GetProjectDetailsResponse(
                project.Name, 
                project.Description, 
                project.IsActive, 
                project.StartDate, 
                project.EndDate, 
                project.CreatedAt, 
                project.UpdatedAt,
                project.DeactivatedAt,
                project.Version);
        }
    }
}
