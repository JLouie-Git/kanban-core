namespace KanbanCore.Infrastructure.Identity;

public sealed class PendingRegistration
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string NormalizedEmail { get; set; } = string.Empty;
    public string SessionHash { get; set; } = string.Empty;
    public string? OtpHash { get; set; }
    public DateTimeOffset OtpExpiresAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public int FailedAttempts { get; set; }
    public int Resends { get; set; }
    public Guid[] VerificationRequestIds { get; set; } = [];
    public uint Version { get; set; }
}

// Kept independently of pending attempts so deletion cannot reset email throttling.
public sealed class RegistrationEmailThrottle
{
    public string NormalizedEmail { get; set; } = string.Empty;
    public DateTimeOffset WindowStartedAt { get; set; }
    public DateTimeOffset LastSentAt { get; set; }
    public int SentCount { get; set; }
}
