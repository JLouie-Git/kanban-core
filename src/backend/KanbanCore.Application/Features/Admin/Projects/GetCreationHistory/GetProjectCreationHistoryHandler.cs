using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Admin.Projects.GetCreationHistory;

public sealed class GetProjectCreationHistoryHandler(
    ICurrentUser currentUser,
    IUserService userService,
    IProjectRepository projectRepository,
    TimeProvider clock)
{
    public async Task<ProjectCreationHistoryDto> HandleAsync(string? rangeSelection, CancellationToken ct)
    {
        await AdminAccessChecks.EnsureActiveAdminAsync(userService, currentUser.UserId, ct);

        var range = rangeSelection switch
        {
            nameof(ProjectCreationRange.Last30Days) => ProjectCreationRange.Last30Days,
            null or nameof(ProjectCreationRange.CurrentYear) => ProjectCreationRange.CurrentYear,
            nameof(ProjectCreationRange.Past5Years) => ProjectCreationRange.Past5Years,
            _ => throw new InvalidInputException("Project creation range must be Last30Days, CurrentYear, or Past5Years.")
        };

        var calculatedAtUtc = clock.GetUtcNow().UtcDateTime;
        var todayUtc = calculatedAtUtc.Date;
        var yearStartUtc = new DateTime(todayUtc.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var nextYearStartUtc = yearStartUtc.AddYears(1);
        var tomorrowUtc = todayUtc.AddDays(1);

        var (startUtc, endUtc) = range switch {
            ProjectCreationRange.Last30Days => (tomorrowUtc.AddDays(-30), tomorrowUtc),
            ProjectCreationRange.CurrentYear => (yearStartUtc, nextYearStartUtc),
            _ => (nextYearStartUtc.AddYears(-5), nextYearStartUtc)
        };

        // Keep all twelve monthly periods in the response and zero-fill future months.
        var countEndUtc = range == ProjectCreationRange.CurrentYear
            ? yearStartUtc.AddMonths(todayUtc.Month)
            : endUtc;
        var counts = await projectRepository.CountProjectCreationsByPeriodAsync(startUtc, countEndUtc, range, ct);
        var periods = new List<ProjectCreationPeriodDto>();

        for (var periodStart = startUtc; periodStart < endUtc; periodStart = NextPeriod(periodStart, range)) {
            var date = DateOnly.FromDateTime(periodStart);
            periods.Add(new ProjectCreationPeriodDto(date, counts.GetValueOrDefault(date)));
        }

        return new ProjectCreationHistoryDto(range, calculatedAtUtc, periods);
    }

    private static DateTime NextPeriod(DateTime periodStart, ProjectCreationRange range)
    {
        return range switch {
            ProjectCreationRange.Last30Days => periodStart.AddDays(1),
            ProjectCreationRange.CurrentYear => periodStart.AddMonths(1),
            _ => periodStart.AddYears(1)
        };
    }
}
