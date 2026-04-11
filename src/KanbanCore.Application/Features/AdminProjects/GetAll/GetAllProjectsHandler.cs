using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.AdminUsers.GetAll;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.AdminProjects.GetAll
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

        public async Task<PagedResponse<ProjectDetailsDto>> HandleAsync(PaginationRequest paginationRequest, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            PaginationValidator.Validate(paginationRequest);

            if (!await _userService.IsActiveUserAsync(requestor, ct) ||
                !await _userService.IsAdminAsync(requestor, ct))
                throw new ForbiddenException("Unauthorized access.");

            return await _projectRepository.GetAllProjectsAsync(
                paginationRequest.Page,
                paginationRequest.PageSize,
                ct
            );
        }
    }
}
