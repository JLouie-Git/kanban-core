using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Admin.Users.GetRegistrationHistory;

public sealed class GetUserRegistrationHistoryHandler(
    ICurrentUser currentUser,
    IUserService userService,
    IUserRegistrationHistoryRepository repository,
    TimeProvider clock)
{
    public async Task<UserRegistrationHistoryDto> HandleAsync(string? rangeSelection, CancellationToken ct)
    {
        await AdminAccessChecks.EnsureActiveAdminAsync(userService, currentUser.UserId, ct);

        var range = rangeSelection switch {
            nameof(UserRegistrationRange.Last30Days) => UserRegistrationRange.Last30Days,
            null or nameof(UserRegistrationRange.CurrentYear) => UserRegistrationRange.CurrentYear,
            nameof(UserRegistrationRange.Past5Years) => UserRegistrationRange.Past5Years,
            _ => throw new InvalidInputException("Registration range must be Last30Days, CurrentYear, or Past5Years.")
        };

        var calculatedAtUtc = clock.GetUtcNow().UtcDateTime;
        var todayUtc = calculatedAtUtc.Date;
        var yearStartUtc = new DateTime(todayUtc.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var nextYearStartUtc = yearStartUtc.AddYears(1);
        var tomorrowUtc = todayUtc.AddDays(1);

        var (startUtc, endUtc, countEndUtc) = range switch {
            UserRegistrationRange.Last30Days => (tomorrowUtc.AddDays(-30), tomorrowUtc, tomorrowUtc),
            UserRegistrationRange.CurrentYear => (yearStartUtc, nextYearStartUtc, yearStartUtc.AddMonths(todayUtc.Month)),
            _ => (nextYearStartUtc.AddYears(-5), nextYearStartUtc, nextYearStartUtc)
        };

        var counts = await repository.CountByPeriodAsync(startUtc, countEndUtc, range, ct);
        var periods = new List<UserRegistrationPeriodDto>();
        
        for (var periodStart = startUtc; periodStart < endUtc; periodStart = NextPeriod(periodStart, range)) {
            var date = DateOnly.FromDateTime(periodStart);
            periods.Add(new UserRegistrationPeriodDto(date, counts.GetValueOrDefault(date)));
        }

        return new UserRegistrationHistoryDto(range, calculatedAtUtc, periods);
    }

    private static DateTime NextPeriod(DateTime periodStart, UserRegistrationRange range)
    {
        return range switch {
            UserRegistrationRange.Last30Days => periodStart.AddDays(1),
            UserRegistrationRange.CurrentYear => periodStart.AddMonths(1),
            _ => periodStart.AddYears(1)
        };
    }
}
