using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Admin.Projects.GetStatistics
{
    public sealed class GetProjectStatisticsHandler(
        ICurrentUser currentUser,
        IUserService userService,
        IProjectRepository projectRepository)
    {
        public async Task<ProjectStatisticsDto> HandleAsync(CancellationToken ct)
        {
            await AdminAccessChecks.EnsureActiveAdminAsync(userService, currentUser.UserId, ct);

            return await projectRepository.GetProjectStatisticsAsync(ct);
        }
    }
}
