using KanbanCore.Application.Features.Projects.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Projects.Update
{
    public sealed class UpdateProjectHandler
    {
        private readonly IProjectRepository _repository;
        private readonly ICurrentUser _currentUser;

        public UpdateProjectHandler(IProjectRepository repository, ICurrentUser currentUser)
        {
            _repository = repository;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, UpdateProjectRequest request, CancellationToken ct)
        {
            var userId = _currentUser.UserId;

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var requestName = request.Name.Trim();
            var requestDescription = request.Description.Trim();

            if (string.IsNullOrWhiteSpace(requestName))
                throw new ArgumentException("Project name is required.", nameof(requestName));

            if (string.IsNullOrWhiteSpace(requestDescription))
                throw new ArgumentException("Project description is required.", nameof(requestDescription));

            var project = await _repository.GetByIdForOwnedProjectAsync(projectId, userId, ct);
            ProjectAccessChecks.EnsureProjectExists(project);

            if (!project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (HasNoChanges(project, requestName, requestDescription, request.StartDate, request.EndDate))
                throw new InvalidInputException("No changes detected.");

            _repository.SetOriginalXmin(project, request.Version);

            project.UpdateInfo(requestName, requestDescription, request.StartDate, request.EndDate);

            await _repository.SaveChangesAsync(ct);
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
