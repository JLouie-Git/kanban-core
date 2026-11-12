using KanbanCore.Application.Common.History;

namespace KanbanCore.Application.Features.Admin.Projects.GetCreationHistory;

public sealed record ProjectCreationHistoryDto(
    HistoryDateRange Range,
    DateTime CalculatedAtUtc,
    IReadOnlyList<HistoryPeriodDto> Periods);
