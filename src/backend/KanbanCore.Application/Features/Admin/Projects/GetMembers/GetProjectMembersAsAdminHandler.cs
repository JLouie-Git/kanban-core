using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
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

        public GetProjectMembersAsAdminHandler(
            ICurrentUser currentUser,
            IUserService userService,
            IProjectRepository projectRepository,
            IProjectMemberRepository projectMemberRepository)
        {
            _currentUser = currentUser;
            _userService = userService;
            _projectRepository = projectRepository;
            _projectMemberRepository = projectMemberRepository;
        }

        public async Task<PagedResponse<ProjectMemberDto>> HandleAsync(
            Guid projectId,
            GetProjectMembersAsAdminRequest request,
            CancellationToken ct)
        {
            var requestor = _currentUser.UserId;
            var isActive = MemberStatusFilterConstants.ToIsActiveFilter(request.Status);
            var paginationRequest = new PaginationRequest(request.Page, request.PageSize);

            PaginationValidator.Validate(paginationRequest);

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var isAdmin = await _userService.IsAdminAsync(requestor, ct);
            if (!await _userService.IsActiveUserAsync(requestor, ct) || !isAdmin)
                throw new ForbiddenException("Unauthorized access.");

            var projectStatus = await _projectRepository.GetProjectStatusAsync(projectId, ct);
            if (!projectStatus.Exists)
                throw new NotFoundException("Project not found.");

            var members = await _projectMemberRepository.GetProjectMembersForAdminAsync(
                projectId,
                paginationRequest.Page,
                paginationRequest.PageSize,
                isActive,
                request.Search,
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
