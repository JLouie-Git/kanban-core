using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Admin.Projects.GetMembers
{
    public sealed class GetProjectMembersAsAdminHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;
        private readonly IProjectMemberRepository _projectMemberRepository;

        public GetProjectMembersAsAdminHandler(ICurrentUser currentUser, IUserService userService, IProjectRepository projectRepository, IProjectMemberRepository projectMemberRepository)
        {
            _currentUser = currentUser;
            _userService = userService;
            _projectRepository = projectRepository;
            _projectMemberRepository = projectMemberRepository;
        }

        public async Task<PagedResponse<ProjectMemberDto>> HandleAsync(Guid projectId, PaginationRequest paginationRequest, string? search, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            PaginationValidator.Validate(paginationRequest);

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var isAdmin = await _userService.IsAdminAsync(requestor, ct);
            if (!await _userService.IsActiveUserAsync(requestor, ct) || !isAdmin)
                throw new ForbiddenException("Unauthorized access.");

            var projectStatus = await _projectRepository.GetProjectStatusAsync(projectId, ct);
            if (!projectStatus.Exists)
                throw new NotFoundException("Project not found.");

            if (!projectStatus.IsActive)
                throw new ConflictException("Project is inactive.");

            var members = await _projectMemberRepository.GetProjectMembersAsync(
                projectId,
                paginationRequest.Page,
                paginationRequest.PageSize,
                includeInactive: isAdmin,
                search,
                ct
            );

            var items = members.Items
                .Select(member => new ProjectMemberDto(
                    member.UserId,
                    member.DisplayName,
                    member.UserName,
                    member.Email,
                    member.ProjectRole,
                    member.JoinedAt,
                    member.LeftAt,
                    member.IsActive))
                .ToList();

            return new PagedResponse<ProjectMemberDto>(
                items,
                members.Page,
                members.PageSize,
                members.TotalCount,
                members.TotalPages);
        }
    }
}
