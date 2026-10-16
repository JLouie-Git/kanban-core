using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Application.Features.Me.ChangePassword
{
    public sealed class ChangeMyPasswordHandler
    {
        private readonly ISecurityEventWriter _securityEvents;
        private readonly ICurrentUser _currentUser;
        private readonly IUserProfileService _userProfileService;

        public ChangeMyPasswordHandler(
            ICurrentUser currentUser,
            IUserProfileService userProfileService,
            ISecurityEventWriter securityEvents)
        {
            _securityEvents = securityEvents;
            _currentUser = currentUser;
            _userProfileService = userProfileService;
        }

        public async Task HandleAsync(ChangeMyPasswordRequest request, CancellationToken ct)
        {
            var userId = _currentUser.UserId;

            await _userProfileService.ChangeMyPasswordAsync(request, userId, ct);
            _securityEvents.Write(new SecurityEvent(
                Action: SecurityAction.PasswordChanged,
                Outcome: SecurityOutcome.Succeeded,
                UserId: userId,
                ActorUserId: userId));
        }
    }
}
