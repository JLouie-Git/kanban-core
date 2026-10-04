namespace KanbanCore.Infrastructure.Options;

public sealed class PasswordRecoveryOptions
{
    public const string SectionName = "Authentication:PasswordRecovery";
    public int QueueCapacity { get; set; } = 100;
}
