using KanbanCore.Application.Common.History;
using KanbanCore.Application.Persistence;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Repositories;

public sealed class UserRegistrationHistoryRepository : IUserRegistrationHistoryRepository
{
    private readonly AppDbContext _db;

    public UserRegistrationHistoryRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<Dictionary<DateOnly, long>> CountByPeriodAsync(
        DateTime startUtc, DateTime endUtc, HistoryDateRange range, CancellationToken ct)
    {
        var groupByMonth = range != HistoryDateRange.Past5Years;
        var groupByDay = range == HistoryDateRange.Last30Days;

        // Npgsql extracts date parts from timestamptz in UTC, independent of the session time zone.
        return _db.Users.AsNoTracking()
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
