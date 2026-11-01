using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Projects.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Projects.Reactivate
{
    public sealed class ReactivateProjectHandler
    {
        private readonly IProjectRepository _repository;
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly IActivityRecorder _activityRecorder;
        private readonly ICurrentUser _currentUser;

        public ReactivateProjectHandler(
            IProjectRepository repository,
            IProjectMemberRepository projectMemberRepository,
            ICurrentUser currentUser,
            IActivityRecorder activityRecorder)
        {
            _repository = repository;
            _projectMemberRepository = projectMemberRepository;
            _activityRecorder = activityRecorder;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, uint version, CancellationToken ct)
        {
            var userId = _currentUser.UserId;

            ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

            var project = await _repository.GetByIdForOwnedProjectWithMembersAsync(projectId, userId, ct);

            ProjectAccessChecks.EnsureProjectExists(project);

            if (project.IsActive)
                return;

            _repository.SetOriginalXmin(project, version);

            var activityId = Guid.NewGuid();
            await _projectMemberRepository.ReactivateProjectWithMemberLimitAsync(
                project,
                ct,
                recordActivity: currentProject =>
                {
                    var activity = ProjectActivity.Create(
                        currentProject,
                        ActivityEventType.ProjectActivated,
                        userId,
                        activityId,
                        changes: [new(ActivityFieldNames.Common.IsActive, bool.FalseString, bool.TrueString)]);

                    _activityRecorder.Record(activity);
                },
                activityId: activityId);
        }
    }
}
