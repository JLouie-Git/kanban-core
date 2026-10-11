using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Admin.Projects.Transfer
{
    public sealed class TransferProjectOwnershipHandler
    {
        private readonly ISecurityEventWriter _securityEvents;
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;
        private readonly IProjectMemberRepository _projectMemberRepository;

        public TransferProjectOwnershipHandler(
            ICurrentUser currentUser,
            IUserService userService,
            IProjectRepository projectRepository,
            IProjectMemberRepository projectMemberRepository,
            ISecurityEventWriter securityEvents)
        {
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

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (string.IsNullOrWhiteSpace(trimmedUserId))
                throw new ArgumentException("User ID is required.", nameof(trimmedUserId));

            if (!await _userService.IsActiveUserAsync(requestor, ct) ||
                !await _userService.IsAdminAsync(requestor, ct))
                throw new ForbiddenException("Unauthorized access.");

            var project = await _projectRepository.GetProjectWithMembersAsync(projectId, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            var targetUserStatus = await _userService.GetUserStatusAsync(trimmedUserId, ct);
            if (targetUserStatus is null)
                throw new NotFoundException("User not found.");

            if (!targetUserStatus.IsActive)
                throw new InvalidOperationException("Target user is inactive.");

            await _projectMemberRepository.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                trimmedUserId,
                transferAsAdmin: true,
                Constants.MaxProjects,
                ct);

            _securityEvents.Write(new SecurityEvent(
                Action: SecurityAction.AdminProjectOwnershipTransferred,
                Outcome: SecurityOutcome.Succeeded,
                UserId: trimmedUserId,
                ActorUserId: requestor,
                ResourceId: projectId));
        }
    }
}
