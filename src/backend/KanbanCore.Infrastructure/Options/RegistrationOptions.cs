namespace KanbanCore.Infrastructure.Options;

public sealed class RegistrationOptions
{
    public const string SectionName = "Registration";
    public int QueueCapacity { get; set; } = 100;
    public int OtpLifetimeMinutes { get; set; } = 3;
    public int SessionLifetimeMinutes { get; set; } = 5;
    public int MaxOtpAttempts { get; set; } = 5;
    public int MaxOtpResends { get; set; } = 2;
    public int EmailCooldownSeconds { get; set; } = 30;
    public int MaxEmailsPerHour { get; set; } = 6;
    public int MaxPendingPerEmail { get; set; } = 3;
    public int MaxPendingRegistrations { get; set; } = 10000;
}
