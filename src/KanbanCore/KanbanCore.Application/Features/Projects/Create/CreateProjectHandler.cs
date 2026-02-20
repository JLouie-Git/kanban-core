using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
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

            if (string.IsNullOrWhiteSpace(request.Name))
                throw new ArgumentException("Name is required.");

            var name = request.Name.Trim();

            // Prevent duplicate project names per owner
            var exists = await _repository.ProjectNameExistsForOwnerAsync(ownerId, name, ct);
            if (exists)
                throw new InvalidOperationException("You already have a project with this name.");

            var project = new Project(name, request.Description, ownerId);

            // Auto-add owner as member
            project.Members.Add(new ProjectMember(project.Id, ownerId, ProjectRoles.Owner));

            await _repository.AddAsync(project, ct);
            await _repository.SaveChangesAsync(ct);

            return new CreateProjectResponse(project.Id, project.Name, project.Description);
        }
    }
}
