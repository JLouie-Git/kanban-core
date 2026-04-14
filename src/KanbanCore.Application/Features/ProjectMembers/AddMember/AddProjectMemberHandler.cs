using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.ProjectMembers.AddMember
{
    public sealed class AddProjectMemberHandler
    {
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly IProjectAccessService _projectAccessService;
        private readonly ICurrentUser _currentUser;

        public AddProjectMemberHandler(IUserService userService, IProjectRepository projectRepository, IProjectMemberRepository projectMemberRepository, IProjectAccessService projectAccessService, ICurrentUser currentUser)
        {
            _userService = userService;
            _projectRepository = projectRepository;
            _projectMemberRepository = projectMemberRepository;
            _projectAccessService = projectAccessService;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, string newMemberId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (string.IsNullOrWhiteSpace(newMemberId))
                throw new ArgumentException("Member Id is required.", nameof(newMemberId));

            var project = await _projectAccessService
                .GetActiveOwnedProjectWithMembersAsync(projectId, requestor, ct);

            if (project.OwnerUserId == newMemberId)
                throw new InvalidOperationException("Project owner cannot be added as a member.");

            var newMemberStatus = await _userService.GetUserStatusAsync(newMemberId, ct);
            if (newMemberStatus is null)
                throw new NotFoundException("User not found.");

            if (!newMemberStatus.IsActive)
                throw new InvalidOperationException("Target user is inactive.");

            if (newMemberStatus.IsAdmin)
                throw new InvalidOperationException("Admin users cannot be added as project members.");

            var existingMember = project.Members.FirstOrDefault(m => m.UserId == newMemberId);
            if (existingMember?.IsActive == true)
                throw new InvalidOperationException("User is already a member.");

            if (existingMember is not null)
                throw new InvalidOperationException(
                    "User is an inactive former member. Use the reactivate member endpoint.");

            var currentProjects = await _projectMemberRepository.GetJoinedProjectCountsAsync(newMemberId, ct);
            if (currentProjects >= Constants.MaxProjects)
                throw new InvalidOperationException("User has reached the maximum number of projects.");

            var added = await _projectMemberRepository.AddMemberIfWithinProjectLimitAsync(
                project,
                newMemberId,
                Constants.MaxProjects,
                ct);

            if (!added)
                throw new InvalidOperationException("User has reached the maximum number of projects.");
        }
    }
}
