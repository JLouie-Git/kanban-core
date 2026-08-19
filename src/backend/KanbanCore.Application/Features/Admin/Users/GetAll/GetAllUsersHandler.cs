using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;

namespace KanbanCore.Application.Features.Admin.Users.GetAll
{
    public sealed class GetAllUsersHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;

        public GetAllUsersHandler(ICurrentUser currentUser, IUserService userService)
        {
            _currentUser = currentUser;
            _userService = userService;
        }

        public async Task<PagedResponse<UserDetailsDto>> HandleAsync(GetAllUsersRequest request, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;
            var paginationRequest = new PaginationRequest(request.Page, request.PageSize);
            var isActive = request.Status.Trim().ToLowerInvariant() switch
            {
                UserStatusFilterConstants.All or "" => (bool?)null,
                UserStatusFilterConstants.Active => true,
                UserStatusFilterConstants.Inactive => false,
                _ => throw new InvalidInputException("User status filter must be all, active, or inactive.")
            };

            PaginationValidator.Validate(paginationRequest);

            if (!await _userService.IsActiveUserAsync(requestor, ct) ||
                !await _userService.IsAdminAsync(requestor, ct))
                throw new ForbiddenException("Unauthorized access.");

            return await _userService.GetAllUsersAsync(
                request.Search,
                isActive,
                paginationRequest.Page,
                paginationRequest.PageSize,
                ct
            );
        }
    }
}
