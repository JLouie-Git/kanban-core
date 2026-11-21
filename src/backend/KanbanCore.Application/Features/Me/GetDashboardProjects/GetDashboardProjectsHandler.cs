using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Me.GetDashboardProjects
{
    public sealed class GetDashboardProjectsHandler
    {
        private const int PreviewLimit = 5;

        private readonly ICurrentUser _currentUser;
        private readonly IProjectRepository _projectRepository;

        public GetDashboardProjectsHandler(ICurrentUser currentUser, IProjectRepository projectRepository)
        {
            _currentUser = currentUser;
            _projectRepository = projectRepository;
        }

        public Task<IReadOnlyList<DashboardProjectDto>> HandleAsync(CancellationToken ct)
        {
            return _projectRepository.GetRecentProjectsForActiveMemberAsync(_currentUser.UserId, PreviewLimit, ct);
        }
    }
}
