using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;

namespace KanbanCore.Application.Features.AdminUsers.Deactivate
{
    public sealed class DeactivateUserHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;

        public DeactivateUserHandler(ICurrentUser currentUser, IUserService userService)
        {
            _currentUser = currentUser;
            _userService = userService;
        }

        public async Task HandleAsync(string userId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;
            var trimmedUserId = userId.Trim();

            if (string.IsNullOrWhiteSpace(trimmedUserId))
                throw new InvalidInputException("User ID is required.");

            if (string.Equals(requestor, trimmedUserId, StringComparison.Ordinal))
                throw new InvalidOperationException("Cannot deactivate self,");

            if (!await _userService.IsAdminAsync(requestor, ct))
                throw new ForbiddenException("Unauthorized access.");

            var userStatus = await _userService.GetUserStatusAsync(trimmedUserId, ct);
            if (userStatus is null)
                throw new NotFoundException("User not found.");

            if (!userStatus.IsActive)
                throw new InvalidOperationException("User is already inactive.");

            if (userStatus.IsAdmin && await _userService.CountActiveAdminsAsync(ct) <= 1)
                throw new InvalidOperationException("Cannot deactivate the last active admin.");

            await _userService.DeactivateUserAsync(trimmedUserId, ct);
        }
    }
}
