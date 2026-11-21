namespace KanbanCore.Application.Features.Admin.Projects.GetStatistics
{
    public sealed record ProjectStatisticsDto(long TotalProjects, long ActiveProjects, long InactiveProjects);
}
