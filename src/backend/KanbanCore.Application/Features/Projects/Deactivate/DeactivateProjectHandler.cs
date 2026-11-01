using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Projects.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Projects.Deactivate
{
    public sealed class DeactivateProjectHandler
    {
        private readonly IProjectRepository _repository;
        private readonly ICurrentUser _currentUSer;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public DeactivateProjectHandler(
            IProjectRepository repository,
            ICurrentUser currentUSer,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _repository = repository;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
            _currentUSer = currentUSer;
        }

        public async Task HandleAsync(Guid projectId, uint version, CancellationToken ct)
        {
            var userId = _currentUSer.UserId;

            ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

            var activityId = Guid.NewGuid();

            // Reload authorization and historical values on each transaction attempt.
            async Task<Project> DeactivateProjectWithActivityAsync(CancellationToken transactionCt)
            {
                var project = await _repository.GetByIdForOwnedProjectWithMembersAsync(projectId, userId, transactionCt);

                ProjectAccessChecks.EnsureProjectExists(project);

                if (!project.IsActive)
                    return project;

                _repository.SetOriginalXmin(project, version);

                project.Deactivate();

                _activityRecorder.Record(ProjectActivity.Create(
                    project, ActivityEventType.ProjectDeactivated, userId, activityId,
                    [new(ActivityFieldNames.Common.IsActive, bool.TrueString, bool.FalseString)]));

                await _repository.SaveChangesAsync(transactionCt);
                return project;
            }

            // Verify the exact activity after a lost commit acknowledgement.
            Task<bool> VerifyProjectOperationCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            await _unitOfWork.ExecuteAsync(
                operation: DeactivateProjectWithActivityAsync,
                verifySucceeded: VerifyProjectOperationCommittedAsync,
                ct: ct);
        }
    }
}
