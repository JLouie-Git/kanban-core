using KanbanCore.Application.Common.Validations;
using KanbanCore.Domain.Enums;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Common.Abstractions;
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
        private readonly IActivityRecorder _activityRecorder;

        public ReactivateProjectMemberHandler(
            IUserService userService,
            IProjectRepository projectRepository,
            IProjectMemberRepository projectMemberRepository,
            IProjectAccessService projectAccessService,
            ICurrentUser currentUser,
            IActivityRecorder activityRecorder)
        {
            _userService = userService;
            _projectRepository = projectRepository;
            _projectMemberRepository = projectMemberRepository;
            _projectAccessService = projectAccessService;
            _currentUser = currentUser;
            _activityRecorder = activityRecorder;
        }

        public async Task HandleAsync(Guid projectId, string memberId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

            if (string.IsNullOrWhiteSpace(memberId))
                throw new ArgumentException("Member Id is required.", nameof(memberId));

            var project = await _projectAccessService
                .GetActiveOwnedProjectWithMembersAsync(projectId, requestor, ct);

            if (project.OwnerUserId == memberId)
                throw new InvalidOperationException("Owner cannot be rejoined as a member.");

            var memberStatus = await _userService.GetUserStatusAsync(memberId, ct);
            ProjectMemberAccessChecks.EnsureActiveTargetUser(memberStatus);

            var existingMember = project.Members.FirstOrDefault(m => m.UserId == memberId);
            if (existingMember is null)
                throw new NotFoundException("User is not a member of this project.");

            if (existingMember.IsActive)
                throw new InvalidOperationException("User is already a member.");

            // Check applies both for brand-new adds and reactivating inactive memberships.
            var hasReachedProjectLimit = await _projectMemberRepository.HasReachedProjectLimitAsync(memberId, ct);
            if (hasReachedProjectLimit)
                throw new InvalidOperationException("User has reached the maximum number of projects.");

            var activityId = Guid.NewGuid();

            var rejoined = await _projectMemberRepository.RejoinMemberIfWithinProjectLimitAsync(
                project,
                memberId,
                ct,
                recordActivity: currentProject =>
                {
                    var activity = MembershipActivity.Create(
                        currentProject,
                        memberId,
                        ActivityEventType.MembershipActivated,
                        requestor,
                        activityId);

                    _activityRecorder.Record(activity);
                },
                activityId: activityId);

            if (!rejoined)
                throw new InvalidOperationException("User has reached the maximum number of projects.");
        }
    }
}
