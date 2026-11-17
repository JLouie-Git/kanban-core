using KanbanCore.Application.Common.History;

namespace KanbanCore.Application.Features.Me.GetDashboardTaskCompletionHistory;

public sealed record DashboardTaskCompletionHistoryDto(
    HistoryDateRange Range,
    IReadOnlyList<HistoryPeriodDto> Periods);
