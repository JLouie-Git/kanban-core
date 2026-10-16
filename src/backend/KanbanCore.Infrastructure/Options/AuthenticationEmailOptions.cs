namespace KanbanCore.Infrastructure.Options;

public sealed class AuthenticationEmailOptions
{
    public const string SectionName = "Authentication:Email";
    public const string SmtpProvider = "Smtp";
    public const string DisabledProvider = "Disabled";

    public string Provider { get; set; } = string.Empty;
    public string VerificationUrl { get; set; } = string.Empty;
    public string PasswordRecoveryUrl { get; set; } = string.Empty;
    public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromMinutes(5);
    public SmtpEmailOptions Smtp { get; set; } = new();
}

public sealed class SmtpEmailOptions
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string FromAddress { get; set; } = string.Empty;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public TimeSpan DeliveryTimeout { get; set; } = TimeSpan.FromSeconds(30);
}
