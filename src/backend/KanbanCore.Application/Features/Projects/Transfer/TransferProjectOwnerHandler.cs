using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Projects.Transfer
{
    public sealed class TransferProjectOwnerHandler
    {
        private readonly IProjectRepository _repository;
        private readonly IUserService _userService;
        private readonly ICurrentUser _currentUser;

        public TransferProjectOwnerHandler(
            IProjectRepository repository,
            IUserService userService,
            ICurrentUser currentUser)
        {
            _repository = repository;
            _userService = userService;
            _currentUser = currentUser;
        }

        public async Task HandleAsync(Guid projectId, TransferProjectOwnerRequest request, CancellationToken ct)
        {
            var userId = _currentUser.UserId;

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var newOwnerId = request.NewOwnerId.Trim();
            if (string.IsNullOrWhiteSpace(newOwnerId))
                throw new ArgumentException("New owner ID is required.", nameof(request));

            var project = await _repository.GetByIdForOwnedProjectWithMembersAsync(projectId, userId, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            var targetUserStatus = await _userService.GetUserStatusAsync(newOwnerId, ct);
            if (targetUserStatus is null)
                throw new NotFoundException("User not found.");

            if (!targetUserStatus.IsActive)
                throw new InvalidOperationException("Target user is inactive.");

            if (!project.Members.Any(member => member.UserId == newOwnerId))
                throw new InvalidOperationException("Member not found in this project.");

            if (project.IsActive)
                project.TransferOwnership(newOwnerId);
            else
                project.TransferOwnershipAsAdmin(newOwnerId);

            await _repository.SaveChangesAsync(ct);
        }
    }
}
