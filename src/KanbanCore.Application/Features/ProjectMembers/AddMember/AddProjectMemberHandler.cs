using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.ProjectMembers.AddMember
{
    public sealed class AddProjectMemberHandler
    {
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly ICurrentUser _currentUser;

        public AddProjectMemberHandler(IUserService userService, IProjectRepository projectRepository, IProjectMemberRepository projectMemberRepository, ICurrentUser currentUser)
        {
            _userService = userService;
            _projectRepository = projectRepository;
            _projectMemberRepository = projectMemberRepository;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, string newMemberId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            var project = await _projectRepository.GetByIdForOwnedProjectWithMembersAsync(projectId, requestor, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            if (!project.IsActive)
                throw new InvalidOperationException("Cannot modify an inactive project.");

            if (project.OwnerUserId == newMemberId)
                throw new InvalidOperationException("Project owner cannot be added as a member.");

            var newMemberStatus = await _userService.GetUserStatusAsync(newMemberId, ct);
            if (newMemberStatus is null)
                throw new NotFoundException("User not found.");

            if (!newMemberStatus.IsActive)
                throw new InvalidOperationException("Target user is inactive.");

            if (await _userService.IsAdminAsync(newMemberId, ct))
                throw new InvalidOperationException("Admin users cannot be added as project members.");

            var currentProjects = await _projectMemberRepository.GetJoinedProjectCountsAsync(newMemberId, ct);
            if (currentProjects >= Constants.MaxProjects)
                throw new InvalidOperationException("User has reached the maximum number of projects.");

            project.AddMember(newMemberId);
            await _projectRepository.SaveChangesAsync(ct);
        }
    }
}
