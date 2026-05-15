using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Projects.Create
{
    public sealed class CreateProjectHandler
    {
        private readonly IProjectRepository _repository;
        private readonly ICurrentUser _currentUser;

        public CreateProjectHandler(IProjectRepository repository, ICurrentUser currentUser)
        {
            _repository = repository;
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

            // Prevent duplicate project names per owner
            var exists = await _repository.ProjectNameExistsForOwnerAsync(ownerId, name, ct);
            if (exists)
                throw new ConflictException("Project name already exists.");

            var project = new Project(
                name,
                description,
                ownerId,
                request.StartDate,
                request.EndDate);

            await _repository.AddAsync(project, ct);
            await _repository.SaveChangesAsync(ct);

            return new CreateProjectResponse(project.Id, project.Name, project.Description);
        }
    }
}
