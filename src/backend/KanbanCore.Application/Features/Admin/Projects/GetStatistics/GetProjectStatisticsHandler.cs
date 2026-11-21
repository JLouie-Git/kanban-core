using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Admin.Projects.GetStatistics
{
    public sealed class GetProjectStatisticsHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IUserService _userService;
        private readonly IProjectRepository _projectRepository;

        public GetProjectStatisticsHandler(
            ICurrentUser currentUser,
            IUserService userService,
            IProjectRepository projectRepository)
        {
            _currentUser = currentUser;
            _userService = userService;
            _projectRepository = projectRepository;
        }

        public async Task<ProjectStatisticsDto> HandleAsync(CancellationToken ct)
        {
            await AdminAccessChecks.EnsureActiveAdminAsync(_userService, _currentUser.UserId, ct);

            return await _projectRepository.GetProjectStatisticsAsync(ct);
        }
    }
}
