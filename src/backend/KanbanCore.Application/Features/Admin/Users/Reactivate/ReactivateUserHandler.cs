using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;

namespace KanbanCore.Application.Features.Admin.Users.Reactivate
{
    public sealed class ReactivateUserHandler
    {
        private readonly ISecurityEventWriter _securityEvents;
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;

        public ReactivateUserHandler(
            ICurrentUser currentUser,
            IUserService userService,
            ISecurityEventWriter securityEvents)
        {
            _securityEvents = securityEvents;
            _currentUser = currentUser;
            _userService = userService;
        }

        public async Task HandleAsync(string userId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;
            var trimmedUserId = userId.Trim();

            if (string.IsNullOrWhiteSpace(trimmedUserId))
                throw new InvalidInputException("User ID is required.");

            await AdminAccessChecks.EnsureActiveAdminAsync(_userService, requestor, ct);

            var userStatus = await _userService.GetUserStatusAsync(trimmedUserId, ct);
            UserAccessChecks.EnsureUserExists(userStatus);

            if (userStatus.IsActive)
                throw new InvalidOperationException("User is already active.");

            var accountReactivated = await _userService.ReactivateUserAsync(trimmedUserId, ct);
            var outcome = accountReactivated
                ? SecurityOutcome.Succeeded
                : SecurityOutcome.NoChange;
            _securityEvents.Write(new SecurityEvent(
                Action: SecurityAction.AccountReactivated,
                Outcome: outcome,
                UserId: trimmedUserId,
                ActorUserId: requestor));
        }
    }
}
