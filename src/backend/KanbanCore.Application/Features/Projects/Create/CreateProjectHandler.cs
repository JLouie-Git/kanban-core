using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Projects.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Projects.Create
{
    public sealed class CreateProjectHandler
    {
        private readonly IProjectRepository _repository;
        private readonly ICurrentUser _currentUser;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public CreateProjectHandler(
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

        public async Task<CreateProjectResponse> HandleAsync(CreateProjectRequest request, CancellationToken ct)
        {
            var ownerId = _currentUser.UserId;
            var name = request.Name.Trim();
            var description = request.Description.Trim();

            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Project name is required.");

            if (string.IsNullOrWhiteSpace(description))
                throw new ArgumentException("Project description is required.");

            var normalizedRequest = request with {
                StartDate = ProjectActivity.NormalizeDate(request.StartDate),
                EndDate = ProjectActivity.NormalizeDate(request.EndDate)
            };

            var activityId = Guid.NewGuid();
            Project? project = null;

            // Recheck duplicate names on each transaction attempt, keeping stable entity and activity IDs.
            async Task<Project> CreateProjectWithActivityAsync(CancellationToken transactionCt)
            {
                // Prevent duplicate project names per owner
                var exists = await _repository.ProjectNameExistsForOwnerAsync(ownerId, name, transactionCt);
                if (exists)
                    throw new ConflictException("Project name already exists.");

                // Precision normalization must not hide an invalid original date range.
                Project.ValidateDateRange(request.StartDate, request.EndDate);

                project ??= new Project(
                    name,
                    description,
                    ownerId,
                    normalizedRequest.StartDate,
                    normalizedRequest.EndDate);

                await _repository.AddAsync(project, transactionCt);
                _activityRecorder.Record(ProjectActivity.Create(
                    project, ActivityEventType.ProjectCreated, ownerId, activityId));

                await _repository.SaveChangesAsync(transactionCt);
                return project;
            }

            // Verify the exact activity after a lost commit acknowledgement.
            Task<bool> VerifyProjectOperationCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var created = await _unitOfWork.ExecuteAsync(
                operation: CreateProjectWithActivityAsync,
                verifySucceeded: VerifyProjectOperationCommittedAsync,
                ct: ct);

            return new CreateProjectResponse(created.Id, created.Name, created.Description);
        }
    }
}
