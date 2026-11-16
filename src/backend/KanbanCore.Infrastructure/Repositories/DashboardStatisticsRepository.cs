using KanbanCore.Application.Features.Me.GetDashboardProjectOutcomes;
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

            var projectCounts = memberProjects
                .GroupBy(_ => 1)
                .Select(projects => new
                {
                    Total = projects.LongCount(),
                    Owned = projects.LongCount(project => project.OwnerUserId == userId)
                });

            var activeMemberProjectIds = memberProjects
                .Where(project => project.IsActive)
                .Select(project => project.Id);

            var taskCounts = _dbContext.TaskItems
                .Where(task => task.AssigneeUserId == userId &&
                    task.IsActive &&
                    task.Board.IsActive &&
                    activeMemberProjectIds.Contains(task.Board.ProjectId))
                .GroupBy(_ => 1)
                .Select(tasks => new
                {
                    Assigned = (long?)tasks.LongCount(),
                    Completed = (long?)tasks.LongCount(task => task.Status.Outcome == StatusOutcome.Completed)
                });

            var statistics = await (
                from projects in projectCounts
                from tasks in taskCounts.DefaultIfEmpty()
                select new DashboardStatisticsDto(
                    projects.Total, projects.Owned, tasks.Assigned ?? 0, tasks.Completed ?? 0))
                .SingleOrDefaultAsync(ct);

            return statistics ?? new DashboardStatisticsDto(0, 0, 0, 0);
        }

        public Task<DashboardProjectOutcomesReadModel?> GetProjectOutcomesForMemberAsync(
            Guid projectId, string userId, CancellationToken ct)
        {
            var selectedProject = _dbContext.Projects
                .Where(project => project.Id == projectId &&
                    project.Members.Any(member => member.UserId == userId && member.IsActive));

            var activeTaskOutcomes = _dbContext.TaskItems
                .Where(task => task.IsActive && task.Board.IsActive)
                .Select(task => new { task.Board.ProjectId, Outcome = (StatusOutcome?)task.Status.Outcome });

            var projectOutcomes =
                from project in selectedProject
                from task in activeTaskOutcomes
                    .Where(task => project.IsActive && task.ProjectId == project.Id)
                    .DefaultIfEmpty()
                group task.Outcome by new { project.Id, project.IsActive } into outcomes
                select new DashboardProjectOutcomesReadModel(
                    outcomes.Key.IsActive,
                    new DashboardProjectOutcomesDto(
                        outcomes.LongCount(outcome => outcome == StatusOutcome.None),
                        outcomes.LongCount(outcome => outcome == StatusOutcome.Completed),
                        outcomes.LongCount(outcome => outcome == StatusOutcome.Cancelled),
                        outcomes.LongCount(outcome => outcome == StatusOutcome.Rejected)));

            return projectOutcomes.SingleOrDefaultAsync(ct);
        }
    }
}
