namespace KanbanCore.Application.Features.Admin.Projects.GetCreationHistory;

public enum ProjectCreationRange
{
    Last30Days,
    CurrentYear,
    Past5Years
}

public sealed record ProjectCreationPeriodDto(DateOnly PeriodStart, long Count);

public sealed record ProjectCreationHistoryDto(
    ProjectCreationRange Range,
    DateTime CalculatedAtUtc,
    IReadOnlyList<ProjectCreationPeriodDto> Periods);
