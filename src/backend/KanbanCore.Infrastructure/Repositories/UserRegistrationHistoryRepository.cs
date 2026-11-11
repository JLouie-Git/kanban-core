using KanbanCore.Application.Features.Admin.Users.GetRegistrationHistory;
using KanbanCore.Application.Persistence;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Repositories;

public sealed class UserRegistrationHistoryRepository(AppDbContext db) : IUserRegistrationHistoryRepository
{
    public Task<Dictionary<DateOnly, long>> CountByPeriodAsync(
        DateTime startUtc, DateTime endUtc, UserRegistrationRange range, CancellationToken ct)
    {
        var groupByMonth = range != UserRegistrationRange.Past5Years;
        var groupByDay = range == UserRegistrationRange.Last30Days;

        // Npgsql extracts date parts from timestamptz in UTC, independent of the session time zone.
        return db.Users.AsNoTracking()
            .Where(user => user.CreatedAt >= startUtc && user.CreatedAt < endUtc)
            .GroupBy(user => new
            {
                user.CreatedAt.Year,
                Month = groupByMonth ? user.CreatedAt.Month : 1,
                Day = groupByDay ? user.CreatedAt.Day : 1
            })
            .Select(group => new { group.Key.Year, group.Key.Month, group.Key.Day, Count = group.LongCount() })
            .ToDictionaryAsync(
                period => new DateOnly(period.Year, period.Month, period.Day),
                period => period.Count,
                ct);
    }
}
