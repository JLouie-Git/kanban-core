using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Projects.Common;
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

            ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

            var project = await _repository.GetProjectOverviewForUserAsync(projectId, userId, ct);

            ProjectAccessChecks.EnsureProjectExists(project);

            var owner = await TryGetOwnerAsync(project.OwnerUserId, ct);
            var isActiveMember = project.Members.Any(member =>
                member.UserId == userId &&
                member.IsActive);

            return new GetProjectDetailsResponse(
                project.Name,
                project.Description,
                project.IsActive,
                project.OwnerUserId == userId,
                isActiveMember,
                project.StartDate,
                project.EndDate,
                project.CreatedAt,
                project.UpdatedAt,
                project.DeactivatedAt,
                owner,
                project.Version);
        }

        private async Task<ProjectOwnerResponse> TryGetOwnerAsync(string ownerUserId, CancellationToken ct)
        {
            try
            {
                var owner = await _userProfileService.GetByIdAsync(ownerUserId, ct);

                return new ProjectOwnerResponse(
                    ownerUserId,
                    owner.DisplayName,
                    owner.UserName,
                    owner.Email);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new ProjectOwnerResponse(
                    ownerUserId,
                    DisplayName: null,
                    UserName: null,
                    Email: null);
            }
        }
    }
}
