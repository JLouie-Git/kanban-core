using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.ProjectMembers.GetMembers
{
    public sealed class GetProjectMembersHandler
    {
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;

        public GetProjectMembersHandler(IProjectMemberRepository projectMemberRepository, IProjectRepository projectRepository, ICurrentUser currentUser)
        {
            _projectMemberRepository = projectMemberRepository;
            _projectRepository = projectRepository;
            _currentUser = currentUser;
        }

        public async Task<PagedResponse<ProjectMemberDto>> HandleAsync(Guid projectId, GetProjectMembersRequest request, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;
            var isActive = MemberStatusFilterConstants.ToIsActiveFilter(request.Status);
            var pagination = new PaginationRequest(request.Page, request.PageSize);

            PaginationValidator.Validate(pagination);

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var canAccessProject = await _projectRepository.CanAccessProjectAsync(projectId, requestor, ct);
            if (!canAccessProject)
                throw new NotFoundException("Project not found.");

            var projectStatus = await _projectRepository.GetProjectStatusAsync(projectId, ct);
            if (!projectStatus.Exists)
                throw new NotFoundException("Project not found.");

            var isOwner = await _projectRepository.IsProjectOwnerAsync(projectId, requestor, ct);

            if (!projectStatus.IsActive && !isOwner)
                throw new ConflictException("Project is inactive.");

            PagedResponse<ProjectMemberReadModel> members;
            if (isOwner) {
                members = await _projectMemberRepository.GetProjectMembersForOwnerAsync(
                    projectId,
                    pagination.Page,
                    pagination.PageSize,
                    isActive,
                    request.Search,
                    ct
                );
            } else {
                members = await _projectMemberRepository.GetProjectMembersForActiveMemberAsync(
                    projectId,
                    pagination.Page,
                    pagination.PageSize,
                    isActive,
                    request.Search,
                    ct
                );
            }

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
