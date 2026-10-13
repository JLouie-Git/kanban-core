using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Admin.Users.Deactivate
{
    public sealed class DeactivateUserHandler
    {
        private readonly ISecurityEventWriter _securityEvents;
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;

        public DeactivateUserHandler(
            ICurrentUser currentUser,
            IUserService userService,
            IProjectRepository projectRepository,
            ISecurityEventWriter securityEvents)
        {
            _securityEvents = securityEvents;
            _currentUser = currentUser;
            _userService = userService;
            _projectRepository = projectRepository;
        }

        public async Task HandleAsync(string userId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;
            var trimmedUserId = userId.Trim();

            if (string.IsNullOrWhiteSpace(trimmedUserId))
                throw new InvalidInputException("User ID is required.");

            if (!await _userService.IsActiveUserAsync(requestor, ct) ||
                !await _userService.IsAdminAsync(requestor, ct))
                throw new ForbiddenException("Unauthorized access.");

            if (string.Equals(requestor, trimmedUserId, StringComparison.Ordinal))
                throw new InvalidOperationException("Cannot deactivate self.");

            var userStatus = await _userService.GetUserStatusAsync(trimmedUserId, ct);
            if (userStatus is null)
                throw new NotFoundException("User not found.");

            if (userStatus.IsActive)
            {
                var activeOwnedProjects = await _projectRepository.GetActiveProjectsOwnedByUserAsync(trimmedUserId, ct);
                if (activeOwnedProjects.Count > 0)
                {
                    var projectNames = string.Join(
                        Environment.NewLine,
                        activeOwnedProjects.Select(project => FormatProjectNameForConflictMessage(project.ProjectName)));
                    throw new ConflictException(
                        $"Cannot deactivate user because they own active projects. Transfer ownership first for:{Environment.NewLine}{projectNames}");
                }
            }

            var accountDeactivated = await _userService.DeactivateUserAsync(trimmedUserId, ct);
            var outcome = accountDeactivated
                ? SecurityOutcome.Succeeded
                : SecurityOutcome.NoChange;
            _securityEvents.Write(new SecurityEvent(
                Action: SecurityAction.AccountDeactivated,
                Outcome: outcome,
                UserId: trimmedUserId,
                ActorUserId: requestor));
        }

        private static string FormatProjectNameForConflictMessage(string projectName)
            => projectName
                .Replace("\r\n", " ")
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Trim();
    }
}
