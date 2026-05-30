using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Admin.Projects.GetDetails
{
    public sealed class GetProjectDetailsAsAdminHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;

        public GetProjectDetailsAsAdminHandler(
            ICurrentUser currentUser,
            IUserService userService,
            IProjectRepository projectRepository)
        {
            _currentUser = currentUser;
            _userService = userService;
            _projectRepository = projectRepository;
        }

        public async Task<ProjectDetailsDto> HandleAsync(Guid projectId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (!await _userService.IsActiveUserAsync(requestor, ct) ||
                !await _userService.IsAdminAsync(requestor, ct))
                throw new ForbiddenException("Unauthorized access.");

            var project = await _projectRepository.GetProjectDetailsAsAdminAsync(projectId, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            return project;
        }
    }
}
