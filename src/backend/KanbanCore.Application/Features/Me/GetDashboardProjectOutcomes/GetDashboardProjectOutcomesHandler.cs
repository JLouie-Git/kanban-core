using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Projects.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Me.GetDashboardProjectOutcomes
{
    public sealed class GetDashboardProjectOutcomesHandler
    {
        private readonly ICurrentUser _currentUser;
        private readonly IDashboardStatisticsRepository _statisticsRepository;

        public GetDashboardProjectOutcomesHandler(
            ICurrentUser currentUser,
            IDashboardStatisticsRepository statisticsRepository)
        {
            _currentUser = currentUser;
            _statisticsRepository = statisticsRepository;
        }

        public async Task<DashboardProjectOutcomesDto> HandleAsync(Guid projectId, CancellationToken ct)
        {
            ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

            var projectOutcomes = await _statisticsRepository.GetProjectOutcomesForMemberAsync(
                projectId, _currentUser.UserId, ct);

            ProjectAccessChecks.EnsureProjectExists(projectOutcomes);

            if (!projectOutcomes.IsProjectActive)
                throw new ConflictException("Project is inactive.");

            return projectOutcomes.Outcomes;
        }
    }
}
