using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.ProjectMembers.Reactivate
{
    public sealed class ReactivateProjectMemberHandler
    {
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly IProjectAccessService _projectAccessService;
        private readonly ICurrentUser _currentUser;

        public ReactivateProjectMemberHandler(IUserService userService, IProjectRepository projectRepository, IProjectMemberRepository projectMemberRepository, IProjectAccessService projectAccessService, ICurrentUser currentUser)
        {
            _userService = userService;
            _projectRepository = projectRepository;
            _projectMemberRepository = projectMemberRepository;
            _projectAccessService = projectAccessService;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, string memberId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (string.IsNullOrWhiteSpace(memberId))
                throw new ArgumentException("Member Id is required.", nameof(memberId));

            var project = await _projectAccessService
                .GetActiveOwnedProjectWithMembersAsync(projectId, requestor, ct);

            if (project.OwnerUserId == memberId)
                throw new InvalidOperationException("Owner cannot be rejoined as a member.");

            var memberStatus = await _userService.GetUserStatusAsync(memberId, ct);
            if (memberStatus is null)
                throw new NotFoundException("User not found.");

            if (!memberStatus.IsActive)
                throw new InvalidOperationException("Target user is inactive.");

            if (memberStatus.IsAdmin)
                throw new InvalidOperationException("Admin users cannot be added as project members.");

            var existingMember = project.Members.FirstOrDefault(m => m.UserId == memberId);
            if (existingMember is null)
                throw new NotFoundException("User is not a member of this project.");

            if (existingMember.IsActive)
                throw new InvalidOperationException("User is already a member.");

            // Check applies both for brand-new adds and reactivating inactive memberships.
            var currentProjects = await _projectMemberRepository.GetJoinedProjectCountsAsync(memberId, ct);
            if (currentProjects >= Constants.MaxProjects)
                throw new InvalidOperationException("User has reached the maximum number of projects.");

            var rejoined = await _projectMemberRepository.RejoinMemberIfWithinProjectLimitAsync(
                project,
                memberId,
                Constants.MaxProjects,
                ct);

            if (!rejoined)
                throw new InvalidOperationException("User has reached the maximum number of projects.");
        }
    }
}
