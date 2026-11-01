using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Projects.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Projects.Transfer
{
    public sealed class TransferProjectOwnerHandler
    {
        private readonly ISecurityEventWriter _securityEvents;
        private readonly IProjectRepository _repository;
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly IUserService _userService;
        private readonly ICurrentUser _currentUser;
        private readonly IActivityRecorder _activityRecorder;

        public TransferProjectOwnerHandler(
            IProjectRepository repository,
            IProjectMemberRepository projectMemberRepository,
            IUserService userService,
            ICurrentUser currentUser,
            ISecurityEventWriter securityEvents,
            IActivityRecorder activityRecorder)
        {
            _activityRecorder = activityRecorder;
            _securityEvents = securityEvents;
            _repository = repository;
            _projectMemberRepository = projectMemberRepository;
            _userService = userService;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, TransferProjectOwnerRequest request, CancellationToken ct)
        {
            var userId = _currentUser.UserId;

            ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

            var newOwnerId = request.NewOwnerId.Trim();
            if (string.IsNullOrWhiteSpace(newOwnerId))
                throw new ArgumentException("New owner ID is required.", nameof(request));

            var project = await _repository.GetByIdForOwnedProjectWithMembersAsync(projectId, userId, ct);
            ProjectAccessChecks.EnsureProjectExists(project);

            await ValidateTargetOwnerAsync(project, newOwnerId, ct);

            var activityId = Guid.NewGuid();
            await _projectMemberRepository.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                newOwnerId,
                transferAsAdmin: false,
                ct: ct,
                recordActivity: (transferredProject, previousOwnerId) =>
                    _activityRecorder.Record(ProjectActivity.OwnershipTransferred(
                        transferredProject, previousOwnerId, userId, activityId)),
                activityId: activityId);

            _securityEvents.Write(new SecurityEvent(
                Action: SecurityAction.ProjectOwnershipTransferred,
                Outcome: SecurityOutcome.Succeeded,
                UserId: newOwnerId,
                ActorUserId: userId,
                ResourceId: projectId));
        }

        private async Task ValidateTargetOwnerAsync(Project project, string newOwnerId, CancellationToken ct)
        {
            var targetUserStatus = await _userService.GetUserStatusAsync(newOwnerId, ct);
            if (targetUserStatus is null)
                throw new NotFoundException("User not found.");

            if (!targetUserStatus.IsActive)
                throw new InvalidOperationException("Target user is inactive.");

            if (!project.Members.Any(member => member.UserId == newOwnerId))
                throw new InvalidOperationException("Member not found in this project.");
        }
    }
}
