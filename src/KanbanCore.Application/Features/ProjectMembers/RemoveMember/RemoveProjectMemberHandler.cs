using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.ProjectMembers.RemoveMember
{
    public sealed class RemoveProjectMemberHandler
    {
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly ICurrentUser _currentUser;

        public RemoveProjectMemberHandler(IUserService userService, IProjectRepository projectRepository, IProjectMemberRepository projectMemberRepository, ICurrentUser currentUser)
        {
            _userService = userService;
            _projectRepository = projectRepository;
            _projectMemberRepository = projectMemberRepository;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, string memberId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (string.IsNullOrWhiteSpace(memberId))
                throw new ArgumentException("Member Id is required.", nameof(memberId));

            var project = await _projectRepository.GetByIdForOwnedProjectWithMembersAsync(projectId, requestor, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            if (!project.IsActive)
                throw new InvalidOperationException("Cannot modify an inactive project.");

            if (project.OwnerUserId == memberId)
                throw new InvalidOperationException("Project owner cannot be removed as a member.");

            // Whether member account is active or inactive
            // member access to a project can be removed
            project.RemoveMember(memberId);
            await _projectRepository.SaveChangesAsync(ct);
        }
    }
}
