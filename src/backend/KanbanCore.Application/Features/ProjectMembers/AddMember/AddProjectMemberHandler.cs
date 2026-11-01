using KanbanCore.Application.Common.Validations;
using KanbanCore.Domain.Enums;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Common.Abstractions;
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
        private readonly IActivityRecorder _activityRecorder;

        public AddProjectMemberHandler(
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

        public async Task HandleAsync(Guid projectId, string newMemberId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

            if (string.IsNullOrWhiteSpace(newMemberId))
                throw new ArgumentException("Member Id is required.", nameof(newMemberId));

            var project = await _projectAccessService
                .GetActiveOwnedProjectWithMembersAsync(projectId, requestor, ct);

            if (project.OwnerUserId == newMemberId)
                throw new InvalidOperationException("Project owner cannot be added as a member.");

            var newMemberStatus = await _userService.GetUserStatusAsync(newMemberId, ct);
            ProjectMemberAccessChecks.EnsureActiveTargetUser(newMemberStatus);

            var existingMember = project.Members.FirstOrDefault(m => m.UserId == newMemberId);
            if (existingMember?.IsActive == true)
                throw new InvalidOperationException("User is already a member.");

            if (existingMember is not null)
                throw new InvalidOperationException(
                    "User is an inactive former member. Use the reactivate member endpoint.");

            var hasReachedProjectLimit = await _projectMemberRepository.HasReachedProjectLimitAsync(newMemberId, ct);
            if (hasReachedProjectLimit)
                throw new InvalidOperationException("User has reached the maximum number of projects.");

            var activityId = Guid.NewGuid();

            var added = await _projectMemberRepository.AddMemberIfWithinProjectLimitAsync(
                project,
                newMemberId,
                ct,
                recordActivity: currentProject =>
                {
                    var activity = MembershipActivity.Create(
                        currentProject,
                        newMemberId,
                        ActivityEventType.MembershipAdded,
                        requestor,
                        activityId);

                    _activityRecorder.Record(activity);
                },
                activityId: activityId);

            if (!added)
                throw new InvalidOperationException("User has reached the maximum number of projects.");
        }
    }
}
