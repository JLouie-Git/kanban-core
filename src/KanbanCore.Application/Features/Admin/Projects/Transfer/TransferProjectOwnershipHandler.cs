using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;

namespace KanbanCore.Application.Features.Admin.Projects.Transfer
{
    public sealed class TransferProjectOwnershipHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;

        public TransferProjectOwnershipHandler(ICurrentUser currentUser, IUserService userService, IProjectRepository projectRepository)
        {
            _currentUser = currentUser;
            _userService = userService;
            _projectRepository = projectRepository;
        }

        public async Task HandleAsync(Guid projectId, string userId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;
            var trimmedUserId = userId.Trim();

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (string.IsNullOrWhiteSpace(trimmedUserId))
                throw new ArgumentException("User ID is required.", nameof(trimmedUserId));

            if (!await _userService.IsActiveUserAsync(requestor, ct) ||
                !await _userService.IsAdminAsync(requestor, ct))
                throw new ForbiddenException("Unauthorized access.");

            var project = await _projectRepository.GetProjectWithMembersAsync(projectId, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            if (!project.IsActive)
                throw new ConflictException("Project is inactive.");

            project.ChangeMemberRole(trimmedUserId, ProjectRoles.Owner);
            await _projectRepository.SaveChangesAsync(ct);
        }
    }
}
