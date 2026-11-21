using KanbanCore.Application.Common.Exceptions;

namespace KanbanCore.Application.Common.History;

internal sealed class HistoryDateWindow
{
    private readonly DateTime _endUtc;

    private HistoryDateWindow(
        HistoryDateRange range, DateTime calculatedAtUtc, DateTime startUtc, DateTime endUtc, DateTime countEndUtc)
    {
        Range = range;
        CalculatedAtUtc = calculatedAtUtc;
        StartUtc = startUtc;
        _endUtc = endUtc;
        CountEndUtc = countEndUtc;
    }

    public HistoryDateRange Range { get; }
    public DateTime CalculatedAtUtc { get; }
    public DateTime StartUtc { get; }
    public DateTime CountEndUtc { get; }

    public static HistoryDateWindow Create(string? rangeSelection, string rangeName, TimeProvider clock)
    {
        var range = rangeSelection switch
        {
            nameof(HistoryDateRange.Last30Days) => HistoryDateRange.Last30Days,
            null or nameof(HistoryDateRange.CurrentYear) => HistoryDateRange.CurrentYear,
            nameof(HistoryDateRange.Past5Years) => HistoryDateRange.Past5Years,
            _ => throw new InvalidInputException($"{rangeName} range must be Last30Days, CurrentYear, or Past5Years.")
        };

        var calculatedAtUtc = clock.GetUtcNow().UtcDateTime;
        var todayUtc = calculatedAtUtc.Date;
        var yearStartUtc = new DateTime(todayUtc.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var nextYearStartUtc = yearStartUtc.AddYears(1);
        var tomorrowUtc = todayUtc.AddDays(1);

        // The monthly response spans the whole year. Only count through the current UTC month.
        var (startUtc, endUtc, countEndUtc) = range switch {
            HistoryDateRange.Last30Days => (tomorrowUtc.AddDays(-30), tomorrowUtc, tomorrowUtc),
            HistoryDateRange.CurrentYear => (yearStartUtc, nextYearStartUtc, yearStartUtc.AddMonths(todayUtc.Month)),
            _ => (nextYearStartUtc.AddYears(-5), nextYearStartUtc, nextYearStartUtc)
        };

        return new HistoryDateWindow(range, calculatedAtUtc, startUtc, endUtc, countEndUtc);
    }

    public IReadOnlyList<HistoryPeriodDto> FillMissingPeriods(IReadOnlyDictionary<DateOnly, long> counts)
    {
        var periods = new List<HistoryPeriodDto>();

        for (var periodStart = StartUtc; periodStart < _endUtc; periodStart = NextPeriod(periodStart)) {
            var date = DateOnly.FromDateTime(periodStart);
            periods.Add(new HistoryPeriodDto(date, counts.GetValueOrDefault(date)));
        }

        return periods.AsReadOnly();
    }

    private DateTime NextPeriod(DateTime periodStart)
    {
        return Range switch {
            HistoryDateRange.Last30Days => periodStart.AddDays(1),
            HistoryDateRange.CurrentYear => periodStart.AddMonths(1),
            _ => periodStart.AddYears(1)
        };
    }
}
