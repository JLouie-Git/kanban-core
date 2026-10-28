using System.Globalization;

namespace KanbanCore.Application.Features.Boards.Common;

internal static class BoardActivityValues
{
    public static DateTime? NormalizeDate(DateTime? value)
    {
        if (!value.HasValue)
            return null;

        // PostgreSQL stores microseconds; compare and record the date that will persist.
        var ticks = value.Value.Ticks - value.Value.Ticks % TimeSpan.TicksPerMicrosecond;
        return new DateTime(ticks, value.Value.Kind);
    }

    public static string? FormatDate(DateTime? value) => value?.ToString("O", CultureInfo.InvariantCulture);
}
