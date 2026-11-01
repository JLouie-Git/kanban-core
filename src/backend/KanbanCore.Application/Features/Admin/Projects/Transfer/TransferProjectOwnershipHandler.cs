using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Application.Features.Projects.Common;

namespace KanbanCore.Application.Features.Admin.Projects.Transfer
{
    public sealed class TransferProjectOwnershipHandler
    {
        private readonly ISecurityEventWriter _securityEvents;
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly IActivityRecorder _activityRecorder;

        public TransferProjectOwnershipHandler(
            ICurrentUser currentUser,
            IUserService userService,
            IProjectRepository projectRepository,
            IProjectMemberRepository projectMemberRepository,
            ISecurityEventWriter securityEvents,
            IActivityRecorder activityRecorder)
        {
            _activityRecorder = activityRecorder;
            _securityEvents = securityEvents;
            _currentUser = currentUser;
            _userService = userService;
            _projectRepository = projectRepository;
            _projectMemberRepository = projectMemberRepository;
        }

        public async Task HandleAsync(Guid projectId, string userId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;
            var trimmedUserId = userId.Trim();

            ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

            if (string.IsNullOrWhiteSpace(trimmedUserId))
                throw new ArgumentException("User ID is required.", nameof(trimmedUserId));

            await AdminAccessChecks.EnsureActiveAdminAsync(_userService, requestor, ct);

            var project = await _projectRepository.GetProjectWithMembersAsync(projectId, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            var targetUserStatus = await _userService.GetUserStatusAsync(trimmedUserId, ct);
            if (targetUserStatus is null)
                throw new NotFoundException("User not found.");

            if (!targetUserStatus.IsActive)
                throw new InvalidOperationException("Target user is inactive.");

            var activityId = Guid.NewGuid();
            await _projectMemberRepository.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                trimmedUserId,
                transferAsAdmin: true,
                ct: ct,
                recordActivity: (transferredProject, previousOwnerId) =>
                    _activityRecorder.Record(ProjectActivity.OwnershipTransferred(
                        transferredProject, previousOwnerId, requestor, activityId)),
                activityId: activityId);

            _securityEvents.Write(new SecurityEvent(
                Action: SecurityAction.AdminProjectOwnershipTransferred,
                Outcome: SecurityOutcome.Succeeded,
                UserId: trimmedUserId,
                ActorUserId: requestor,
                ResourceId: projectId));
        }
    }
}
