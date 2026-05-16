using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Projects.GetDetails
{
    public sealed class GetProjectDetailsHandler
    {
        private readonly IProjectRepository _repository;
        private readonly ICurrentUser _currentUser;
        private readonly IUserProfileService _userProfileService;

        public GetProjectDetailsHandler(
            IProjectRepository repository,
            ICurrentUser currentUser,
            IUserProfileService userProfileService)
        {
            _repository = repository;
            _currentUser = currentUser;
            _userProfileService = userProfileService;
        }

        public async Task<GetProjectDetailsResponse> HandleAsync(Guid projectId, CancellationToken ct)
        {
            var userId = _currentUser.UserId;

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var project = await _repository.GetProjectOverviewForUserAsync(projectId, userId, ct);

            if (project is null)
                throw new NotFoundException("Project not found.");

            var owner = await _userProfileService.GetByIdAsync(project.OwnerUserId, ct);

            return new GetProjectDetailsResponse(
                project.Name,
                project.Description,
                project.IsActive,
                project.StartDate,
                project.EndDate,
                project.CreatedAt,
                project.UpdatedAt,
                project.DeactivatedAt,
                new ProjectOwnerResponse(
                    project.OwnerUserId,
                    owner.DisplayName,
                    owner.UserName,
                    owner.Email),
                project.Version);
        }
    }
}
