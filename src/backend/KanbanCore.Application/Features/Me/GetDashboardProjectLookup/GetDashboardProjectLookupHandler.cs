using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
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
            string? search, PaginationRequest pagination, bool recentFirst, CancellationToken ct)
        {
            PaginationValidator.Validate(pagination);

            if (search?.Contains('\0') == true)
                throw new InvalidInputException("Project search cannot contain a null character.");

            return _projectRepository.GetDashboardProjectLookupAsync(
                _currentUser.UserId, search, pagination.Page, pagination.PageSize, recentFirst, ct);
        }
    }
}
