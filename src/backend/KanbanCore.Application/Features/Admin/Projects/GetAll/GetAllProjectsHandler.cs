using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Admin.Projects.GetAll
{
    public sealed class GetAllProjectsHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;

        public GetAllProjectsHandler(ICurrentUser currentUser, IUserService userService, IProjectRepository projectRepository)
        {
            _currentUser = currentUser;
            _userService = userService;
            _projectRepository = projectRepository;
        }

        public async Task<PagedResponse<ProjectDetailsDto>> HandleAsync(GetAllProjectsRequest request, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;
            var paginationRequest = new PaginationRequest(request.Page, request.PageSize);
            var isActive = request.Status.Trim().ToLowerInvariant() switch
            {
                ProjectStatusFilterConstants.All or "" => (bool?)null,
                ProjectStatusFilterConstants.Active => true,
                ProjectStatusFilterConstants.Inactive => false,
                _ => throw new InvalidInputException("Project status filter must be all, active, or inactive.")
            };

            PaginationValidator.Validate(paginationRequest);

            if (!await _userService.IsActiveUserAsync(requestor, ct) ||
                !await _userService.IsAdminAsync(requestor, ct))
                throw new ForbiddenException("Unauthorized access.");

            return await _projectRepository.GetAllProjectsAsync(
                request.Search,
                isActive,
                request.OwnerId,
                paginationRequest.Page,
                paginationRequest.PageSize,
                ct
            );
        }
    }
}
