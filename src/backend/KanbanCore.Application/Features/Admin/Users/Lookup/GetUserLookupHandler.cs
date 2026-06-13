using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;

namespace KanbanCore.Application.Features.Admin.Users.Lookup
{
    public sealed class GetUserLookupHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;

        public GetUserLookupHandler(ICurrentUser currentUser, IUserService userService)
        {
            _currentUser = currentUser;
            _userService = userService;
        }

        public async Task<PagedResponse<UserLookupDto>> HandleAsync(
            GetUserLookupRequest request,
            CancellationToken ct)
        {
            var requestor = _currentUser.UserId;
            var paginationRequest = new PaginationRequest(request.Page, request.PageSize);
            PaginationValidator.Validate(paginationRequest);

            if (!await _userService.IsActiveUserAsync(requestor, ct) ||
                !await _userService.IsAdminAsync(requestor, ct))
                throw new ForbiddenException("Unauthorized access.");

            return await _userService.GetUserLookupAsync(
                request.Search,
                paginationRequest.Page,
                paginationRequest.PageSize,
                ct);
        }
    }
}
