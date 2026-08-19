using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Projects.Transfer
{
    public sealed class GetProjectOwnerTransferCandidatesHandler
    {
        private readonly IProjectRepository _projectRepository;
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly ICurrentUser _currentUser;

        public GetProjectOwnerTransferCandidatesHandler(
            IProjectRepository projectRepository,
            IProjectMemberRepository projectMemberRepository,
            ICurrentUser currentUser)
        {
            _projectRepository = projectRepository;
            _projectMemberRepository = projectMemberRepository;
            _currentUser = currentUser;
        }

        public async Task<PagedResponse<AvailableUserDto>> HandleAsync(
            Guid projectId,
            GetProjectOwnerTransferCandidatesRequest request,
            CancellationToken ct)
        {
            var userId = _currentUser.UserId;
            var pagination = new PaginationRequest(request.Page, request.PageSize);
            PaginationValidator.Validate(pagination);

            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (!await _projectRepository.IsProjectOwnerAsync(projectId, userId, ct))
                throw new NotFoundException("Project not found.");

            var projectStatus = await _projectRepository.GetProjectStatusAsync(projectId, ct);
            if (!projectStatus.Exists)
                throw new NotFoundException("Project not found.");

            var candidates = await _projectMemberRepository.GetOwnerTransferCandidatesAsync(
                projectId,
                pagination.Page,
                pagination.PageSize,
                projectStatus.IsActive ? true : null,
                request.Search,
                ct);

            var items = candidates.Items
                .Select(member => new AvailableUserDto(
                    member.UserId,
                    member.DisplayName,
                    member.Email))
                .ToList();

            return new PagedResponse<AvailableUserDto>(
                items,
                candidates.Page,
                candidates.PageSize,
                candidates.TotalCount,
                candidates.TotalPages);
        }
    }
}
