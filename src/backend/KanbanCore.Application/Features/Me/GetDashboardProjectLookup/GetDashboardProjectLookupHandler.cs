using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Me.GetDashboardProjectLookup
{
    public sealed class GetDashboardProjectLookupHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IProjectRepository _projectRepository;

        public GetDashboardProjectLookupHandler(ICurrentUser currentUser, IProjectRepository projectRepository)
        {
            _currentUser = currentUser;
            _projectRepository = projectRepository;
        }

        public Task<PagedResponse<DashboardProjectLookupDto>> HandleAsync(
            string? search, PaginationRequest pagination, CancellationToken ct)
        {
            PaginationValidator.Validate(pagination);

            return _projectRepository.GetDashboardProjectLookupAsync(
                _currentUser.UserId, search, pagination.Page, pagination.PageSize, ct);
        }
    }
}
