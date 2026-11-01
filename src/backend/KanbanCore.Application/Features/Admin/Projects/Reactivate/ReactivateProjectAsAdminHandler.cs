using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Features.Projects.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Admin.Projects.Reactivate
{
    public sealed class ReactivateProjectAsAdminHandler
    {
        private readonly ISecurityEventWriter _securityEvents;
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly IActivityRecorder _activityRecorder;

        public ReactivateProjectAsAdminHandler(
            ICurrentUser currentUser,
            IUserService userService,
            IProjectRepository projectRepository,
            IProjectMemberRepository projectMemberRepository,
            ISecurityEventWriter securityEvents,
            IActivityRecorder activityRecorder)
        {
            _securityEvents = securityEvents;
            _currentUser = currentUser;
            _userService = userService;
            _projectRepository = projectRepository;
            _projectMemberRepository = projectMemberRepository;
            _activityRecorder = activityRecorder;
        }

        public async Task HandleAsync(Guid projectId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

            await AdminAccessChecks.EnsureActiveAdminAsync(_userService, requestor, ct);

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

            var activityId = Guid.NewGuid();
            var projectReactivated = await _projectMemberRepository.ReactivateProjectWithMemberLimitAsync(
                project,
                ct,
                recordActivity: currentProject =>
                {
                    var activity = ProjectActivity.Create(
                        currentProject,
                        ActivityEventType.ProjectActivated,
                        requestor,
                        activityId,
                        changes: [new(ActivityFieldNames.Common.IsActive, bool.FalseString, bool.TrueString)]);

                    _activityRecorder.Record(activity);
                },
                activityId: activityId);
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
