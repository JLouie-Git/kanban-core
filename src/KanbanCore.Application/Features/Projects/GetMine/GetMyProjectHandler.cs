using KanbanCore.Application.Common.Abstractions;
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

        public async Task<List<GetMyProjectResponse>> HandleAsync(CancellationToken ct)
        {
            var projects = await _repository.GetMyProjectOverviewsAsync(_currentUser.UserId, ct);
            return projects.Select(p => new GetMyProjectResponse(p.Id, p.Name, p.Description, p.IsActive)).ToList();
        }
    }
}
