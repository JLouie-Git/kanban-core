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

        public async Task<List<MyProjectSummary>> HandleAsync(CancellationToken ct)
        {
            var projects = await _repository.GetMyProjectAsync(_currentUser.UserId, ct);
            return projects.Select(p => new MyProjectSummary(p.Id, p.Name, p.Description)).ToList();
        }
    }
}
