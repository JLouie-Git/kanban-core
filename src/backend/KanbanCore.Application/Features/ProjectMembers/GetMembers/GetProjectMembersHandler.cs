using KanbanCore.Application.Common.Abstractions;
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

        public async Task<PagedResponse<ProjectMemberDto>> HandleAsync(Guid projectId, PaginationRequest pagination, string? search, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            PaginationValidator.Validate(pagination);

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var canAccessProject = await _projectRepository.CanAccessProjectAsync(projectId, requestor, ct);
            if (!canAccessProject)
                throw new NotFoundException("Project not found.");

            var projectStatus = await _projectRepository.GetProjectStatusAsync(projectId, ct);
            if (!projectStatus.Exists)
                throw new NotFoundException("Project not found.");

            if (!projectStatus.IsActive)
                throw new ConflictException("Project is inactive.");

            var isOwner = await _projectRepository.IsProjectOwnerAsync(projectId, requestor, ct);

            var members = await _projectMemberRepository.GetProjectMembersAsync(
                projectId,
                pagination.Page,
                pagination.PageSize,
                includeInactive: isOwner,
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
