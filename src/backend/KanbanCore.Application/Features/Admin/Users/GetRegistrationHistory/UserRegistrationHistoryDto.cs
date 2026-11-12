using KanbanCore.Application.Common.History;

namespace KanbanCore.Application.Features.Admin.Users.GetRegistrationHistory;

public sealed record UserRegistrationHistoryDto(
    HistoryDateRange Range,
    DateTime CalculatedAtUtc,
    IReadOnlyList<HistoryPeriodDto> Periods);
