using KanbanCore.Application.Common.History;

namespace KanbanCore.Application.Persistence;

public interface IUserRegistrationHistoryRepository
{
    Task<Dictionary<DateOnly, long>> CountByPeriodAsync(
        DateTime startUtc, DateTime endUtc, HistoryDateRange range, CancellationToken ct);
}
