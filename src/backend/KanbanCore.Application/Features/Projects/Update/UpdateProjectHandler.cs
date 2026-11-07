using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Projects.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Projects.Update
{
    public sealed class UpdateProjectHandler
    {
        private readonly IProjectRepository _repository;
        private readonly ICurrentUser _currentUser;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public UpdateProjectHandler(
            IProjectRepository repository,
            ICurrentUser currentUser,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _repository = repository;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, UpdateProjectRequest request, CancellationToken ct)
        {
            var userId = _currentUser.UserId;

            ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

            var requestName = request.Name.Trim();
            var requestDescription = request.Description.Trim();

            if (string.IsNullOrWhiteSpace(requestName))
                throw new ArgumentException("Project name is required.", nameof(requestName));

            if (string.IsNullOrWhiteSpace(requestDescription))
                throw new ArgumentException("Project description is required.", nameof(requestDescription));

            var normalizedRequest = request with {
                StartDate = ProjectActivity.NormalizeDate(request.StartDate),
                EndDate = ProjectActivity.NormalizeDate(request.EndDate)
            };

            var activityId = Guid.NewGuid();

            // Reload authorization and historical values on each transaction attempt.
            async Task<Project> UpdateProjectWithActivityAsync(CancellationToken transactionCt)
            {
                var project = await _repository.GetByIdForOwnedProjectAsync(projectId, userId, transactionCt);
                ProjectAccessChecks.EnsureProjectExists(project);

                if (!project.IsActive)
                    throw new ConflictException("Project is inactive.");

                // Validate original input before comparing the values that PostgreSQL will store.
                Project.ValidateDateRange(request.StartDate, request.EndDate);

                if (HasNoChanges(
                    project,
                    requestName,
                    requestDescription,
                    normalizedRequest.StartDate,
                    normalizedRequest.EndDate))
                    throw new InvalidInputException("No changes detected.");

                _repository.SetOriginalXmin(project, request.Version);

                var changes = new List<ActivityFieldChangeRequest>();
                AddChange(changes, ActivityFieldNames.Project.Name, project.Name, requestName);
                AddChange(changes, ActivityFieldNames.Project.Description, project.Description, requestDescription);
                AddChange(changes, ActivityFieldNames.Project.StartDate,
                    ProjectActivity.FormatDate(project.StartDate), ProjectActivity.FormatDate(normalizedRequest.StartDate));
                AddChange(changes, ActivityFieldNames.Project.EndDate,
                    ProjectActivity.FormatDate(project.EndDate), ProjectActivity.FormatDate(normalizedRequest.EndDate));

                project.UpdateInfo(
                    requestName,
                    requestDescription,
                    normalizedRequest.StartDate,
                    normalizedRequest.EndDate);

                _activityRecorder.Record(ProjectActivity.Create(
                    project, ActivityEventType.ProjectUpdated, userId, activityId, changes));

                await _repository.SaveChangesAsync(transactionCt);
                return project;
            }

            // Verify the exact activity after a lost commit acknowledgement.
            Task<bool> VerifyProjectOperationCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            await _unitOfWork.ExecuteAsync(
                operation: UpdateProjectWithActivityAsync,
                verifySucceeded: VerifyProjectOperationCommittedAsync,
                ct: ct);
        }

        private static void AddChange(
            List<ActivityFieldChangeRequest> changes, string fieldName, string? oldValue, string? newValue)
        {
            if (oldValue != newValue)
                changes.Add(new(fieldName, oldValue, newValue));
        }

        private static bool HasNoChanges(
            Domain.Entities.Project project,
            string name,
            string description,
            DateTime? startDate,
            DateTime? endDate)
        {
            return project.Name == name &&
                project.Description == description &&
                project.StartDate == startDate &&
                project.EndDate == endDate;
        }
    }
}
