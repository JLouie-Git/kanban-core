using KanbanCore.Application.Features.Me.GetDashboardStatistics;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Repositories
{
    public sealed class DashboardStatisticsRepository : IDashboardStatisticsRepository
    {
        private readonly KanbanDbContext _dbContext;

        public DashboardStatisticsRepository(KanbanDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task<DashboardStatisticsDto> GetForUserAsync(string userId, CancellationToken ct)
        {
            var memberProjects = _dbContext.Projects
                .Where(project => project.Members.Any(member => member.UserId == userId && member.IsActive));

            var projectCounts = await memberProjects
                .GroupBy(_ => 1)
                .Select(projects => new
                {
                    Total = projects.LongCount(),
                    Owned = projects.LongCount(project => project.OwnerUserId == userId)
                })
                .SingleOrDefaultAsync(ct);

            var activeMemberProjectIds = memberProjects
                .Where(project => project.IsActive)
                .Select(project => project.Id);

            var taskCounts = await _dbContext.TaskItems
                .Where(task => task.AssigneeUserId == userId &&
                    task.IsActive &&
                    task.Board.IsActive &&
                    activeMemberProjectIds.Contains(task.Board.ProjectId))
                .GroupBy(_ => 1)
                .Select(tasks => new
                {
                    Assigned = tasks.LongCount(),
                    Completed = tasks.LongCount(task => task.Status.Outcome == StatusOutcome.Completed)
                })
                .SingleOrDefaultAsync(ct);

            return new DashboardStatisticsDto(
                projectCounts?.Total ?? 0,
                projectCounts?.Owned ?? 0,
                taskCounts?.Assigned ?? 0,
                taskCounts?.Completed ?? 0);
        }
    }
}
