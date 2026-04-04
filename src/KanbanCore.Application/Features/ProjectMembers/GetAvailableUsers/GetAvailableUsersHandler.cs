using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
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

            var pagination = new PaginationRequest(request.Page, request.PageSize);
            PaginationValidator.Validate(pagination);

            if (request.ProjectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(request.ProjectId));

            // Returns not found
            // even if project exist but requestor is not the owner.
            if (!await _projectRepository.IsProjectOwnerAsync(request.ProjectId, requestor, ct))
                throw new NotFoundException("Project not found.");

            var projectStatus = await _projectRepository.GetProjectStatusAsync(request.ProjectId, ct);
            if (!projectStatus.Exists)
                throw new NotFoundException("Project not found.");

            if (!projectStatus.IsActive)
                throw new ConflictException("Project is inactive.");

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
