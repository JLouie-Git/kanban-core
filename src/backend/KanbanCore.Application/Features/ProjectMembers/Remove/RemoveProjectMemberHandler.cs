using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.ProjectMembers.Remove
{
    public sealed class RemoveProjectMemberHandler
    {
        private readonly IProjectAccessService _projectAccessService;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;

        public RemoveProjectMemberHandler(IProjectAccessService projectAccessService, IProjectRepository projectRepository, ICurrentUser currentUser)
        {
            _projectAccessService = projectAccessService;
            _projectRepository = projectRepository;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, string memberId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (string.IsNullOrWhiteSpace(memberId))
                throw new ArgumentException("Member Id is required.", nameof(memberId));

            var project = await _projectAccessService
                .GetActiveOwnedProjectWithMembersAsync(projectId, requestor, ct);

            if (project.OwnerUserId == memberId)
                throw new InvalidOperationException("Project owner cannot be removed as a member.");

            var member = project.Members.FirstOrDefault(m => m.UserId == memberId)
                ?? throw new InvalidOperationException("User is not a member of this project.");

            if (!member.IsActive)
                return;

            // Whether member account is active or inactive
            // member access to a project can be removed
            project.RemoveMember(memberId);
            await _projectRepository.SaveChangesAsync(ct);
        }
    }
}
