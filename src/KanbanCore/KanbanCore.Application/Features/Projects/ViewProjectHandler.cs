using KanbanCore.Application.DTOs;
using KanbanCore.Application.Interfaces;

namespace KanbanCore.Application.Features.Projects
{
    public sealed class ViewProjectHandler
    {
        private readonly IProjectRepository _repository;
        private readonly ICurrentUser _currentUser;

        public ViewProjectHandler(IProjectRepository repository, ICurrentUser currentUser)
        {
            _repository = repository;
            _currentUser = currentUser;
        }

        public async Task<List<OwnProjectSummary>> HandleAsync(CancellationToken ct)
        {
            var projects = await _repository.GetOwnProjectAsync(_currentUser.UserId, ct);
            return projects.Select(p => new OwnProjectSummary(p.Id, p.Name, p.Description)).ToList();
        }
    }
}
