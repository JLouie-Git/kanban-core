using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Admin.Projects.Lookup
{
    public sealed class GetProjectLookupHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;

        public GetProjectLookupHandler(
            ICurrentUser currentUser,
            IUserService userService,
            IProjectRepository projectRepository)
        {
            _currentUser = currentUser;
            _userService = userService;
            _projectRepository = projectRepository;
        }

        public async Task<PagedResponse<ProjectLookupDto>> HandleAsync(
            GetProjectLookupRequest request,
            CancellationToken ct)
        {
            var requestor = _currentUser.UserId;
            var paginationRequest = new PaginationRequest(request.Page, request.PageSize);
            PaginationValidator.Validate(paginationRequest);

            if (!await _userService.IsActiveUserAsync(requestor, ct) ||
                !await _userService.IsAdminAsync(requestor, ct))
                throw new ForbiddenException("Unauthorized access.");

            return await _projectRepository.GetProjectLookupAsync(
                request.Search,
                paginationRequest.Page,
                paginationRequest.PageSize,
                ct);
        }
    }
}
