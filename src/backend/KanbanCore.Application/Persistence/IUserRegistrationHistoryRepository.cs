using KanbanCore.Application.Features.Admin.Users.GetRegistrationHistory;

namespace KanbanCore.Application.Persistence;

public interface IUserRegistrationHistoryRepository
{
    Task<Dictionary<DateOnly, long>> CountByPeriodAsync(
        DateTime startUtc, DateTime endUtc, UserRegistrationRange range, CancellationToken ct);
}
