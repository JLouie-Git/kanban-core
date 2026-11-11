namespace KanbanCore.Application.Features.Admin.Users.GetStatistics
{
    public sealed record UserAccountStatisticsDto(long TotalUsers, long ActiveUsers, long DeactivatedUsers);
}
