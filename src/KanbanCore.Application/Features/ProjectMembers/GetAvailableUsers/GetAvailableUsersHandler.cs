using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers
{
    public sealed class GetAvailableUsersHandler
    {
        private readonly IProjectRepository _projectRepository;
        private readonly IUserService _userService;
        private readonly ICurrentUser _currentUser;

        public GetAvailableUsersHandler(IProjectRepository projectRepository, IUserService userService, ICurrentUser currentUser) 
        {
            _projectRepository = projectRepository;
            _userService = userService;
            _currentUser = currentUser;
        }

        public async Task<PagedResponse<AvailableUserDto>> HandleAsync(GetAvailableUsersRequest request, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            if (request.Page < 1)
                throw new ArgumentOutOfRangeException(nameof(request.Page), "Page must be greater than or equal to 1.");

            if (request.PageSize < 1 || request.PageSize > 100)
                throw new ArgumentOutOfRangeException(nameof(request.PageSize), "PageSize must be between 1 and 100.");

            if (!await _projectRepository.IsProjectOwner(request.ProjectId, requestor, ct))
                throw new ForbiddenException("You are not authorized to access this resource.");

            if (!await _projectRepository.IsProjectActive(request.ProjectId, ct))
                throw new InvalidOperationException("Project is inactive.");

            return await _userService.GetAvailableUsersForProjectAsync(
                request.ProjectId,
                request.Search,
                request.Page,
                request.PageSize,
                ct
            );
        }
    }
}
