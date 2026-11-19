using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Projects.GetMine
{
    public sealed class GetMyProjectHandler
    {
        private readonly IProjectRepository _repository;
        private readonly ICurrentUser _currentUser;

        public GetMyProjectHandler(IProjectRepository repository, ICurrentUser currentUser)
        {
            _repository = repository;
            _currentUser = currentUser;
        }

        public async Task<PagedResponse<GetMyProjectResponse>> HandleAsync(
            PaginationRequest pagination,
            bool ownedByMe,
            bool? isActive,
            string? search,
            CancellationToken ct)
        {
            PaginationValidator.Validate(pagination);
            if (search?.Contains('\0') == true)
                throw new InvalidInputException("Project search cannot contain a null character.");

            var projects = await _repository.GetMyProjectOverviewsAsync(
                _currentUser.UserId,
                pagination.Page,
                pagination.PageSize,
                ownedByMe,
                isActive,
                search,
                ct);

            var items = projects.Items
                .Select(p => new GetMyProjectResponse(
                    p.Id,
                    p.Name,
                    p.Description,
                    p.IsActive,
                    p.UpdatedAt,
                    p.BoardCount,
                    p.MemberCount))
                .ToList();

            return new PagedResponse<GetMyProjectResponse>(
                items,
                projects.Page,
                projects.PageSize,
                projects.TotalCount,
                projects.TotalPages);
        }
    }
}
