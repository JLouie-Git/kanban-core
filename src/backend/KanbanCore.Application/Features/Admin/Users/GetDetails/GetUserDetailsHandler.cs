using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Admin.Users.GetAll;

namespace KanbanCore.Application.Features.Admin.Users.GetDetails
{
    public sealed class GetUserDetailsHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;

        public GetUserDetailsHandler(ICurrentUser currentUser, IUserService userService)
        {
            _currentUser = currentUser;
            _userService = userService;
        }

        public async Task<UserDetailsDto> HandleAsync(string userId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;
            var trimmedUserId = userId.Trim();

            if (string.IsNullOrWhiteSpace(trimmedUserId))
                throw new InvalidInputException("User id is required.");

            if (!await _userService.IsActiveUserAsync(requestor, ct) ||
                !await _userService.IsAdminAsync(requestor, ct))
                throw new ForbiddenException("Unauthorized access.");

            return await _userService.GetUserDetailsAsync(trimmedUserId, ct);
        }
    }
}
