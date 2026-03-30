using KanbanCore.Application.Common.Abstractions;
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

        public async Task<PagedResponse<ProjectMemberDto>> HandleAsync(Guid projectId, PaginationRequest pagination, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            PaginationValidator.Validate(pagination);

            if (!await _projectRepository.IsProjectActive(projectId, ct))
                throw new InvalidOperationException("Project is inactive.");

            return await _projectMemberRepository.GetProjectMembersAsync(
                projectId,
                pagination.Page,
                pagination.PageSize,
                ct
            );
        }
    }
}
