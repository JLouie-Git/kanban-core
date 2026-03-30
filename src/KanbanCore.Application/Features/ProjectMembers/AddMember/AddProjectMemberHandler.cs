using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.ProjectMembers.AddMember
{
    public sealed class AddProjectMemberHandler
    {
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;

        public AddProjectMemberHandler(IUserService userService, IProjectRepository projectRepository, ICurrentUser currentUser)
        {
            _userService = userService;
            _projectRepository = projectRepository;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, string newMemberId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            var project = await _projectRepository.GetByIdForOwnedProjectAsync(projectId, requestor, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            if (!await _userService.UserExistsAsync(newMemberId, ct))
                throw new NotFoundException("User not found.");

            project.AddMember(newMemberId);
            await _projectRepository.SaveChangesAsync(ct);
        }
    }
}
