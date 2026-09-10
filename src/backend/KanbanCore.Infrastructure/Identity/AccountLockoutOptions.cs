namespace KanbanCore.Infrastructure.Identity;

public sealed class AccountLockoutOptions
{
    public const string SectionName = "Authentication:Lockout";
    public int MaxFailedAccessAttempts { get; set; } = 5;
    public TimeSpan InitialDuration { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan MaximumDuration { get; set; } = TimeSpan.FromMinutes(30);
}
