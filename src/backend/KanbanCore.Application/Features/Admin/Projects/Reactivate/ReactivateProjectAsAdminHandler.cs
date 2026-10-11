using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Admin.Projects.Reactivate
{
    public sealed class ReactivateProjectAsAdminHandler
    {
        private readonly ISecurityEventWriter _securityEvents;
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;
        private readonly IProjectMemberRepository _projectMemberRepository;

        public ReactivateProjectAsAdminHandler(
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

        public async Task HandleAsync(Guid projectId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (!await _userService.IsActiveUserAsync(requestor, ct) ||
                !await _userService.IsAdminAsync(requestor, ct))
                throw new ForbiddenException("Unauthorized access.");

            var project = await _projectRepository.GetProjectWithMembersAsync(projectId, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            if (project.IsActive)
            {
                _securityEvents.Write(new SecurityEvent(
                    Action: SecurityAction.AdminProjectReactivated,
                    Outcome: SecurityOutcome.NoChange,
                    ActorUserId: requestor,
                    ResourceId: projectId));
                return;
            }

            var projectReactivated = await _projectMemberRepository.ReactivateProjectWithMemberLimitAsync(
                project,
                Constants.MaxProjects,
                ct);
            var outcome = projectReactivated
                ? SecurityOutcome.Succeeded
                : SecurityOutcome.NoChange;
            _securityEvents.Write(new SecurityEvent(
                Action: SecurityAction.AdminProjectReactivated,
                Outcome: outcome,
                ActorUserId: requestor,
                ResourceId: projectId));
        }
    }
}
