namespace KanbanCore.Application.Features.Admin.Users.GetRegistrationHistory;

public enum UserRegistrationRange
{
    Last30Days,
    CurrentYear,
    Past5Years
}

public sealed record UserRegistrationPeriodDto(DateOnly PeriodStart, long Count);

public sealed record UserRegistrationHistoryDto(
    UserRegistrationRange Range,
    DateTime CalculatedAtUtc,
    IReadOnlyList<UserRegistrationPeriodDto> Periods);
