namespace KanbanCore.Api.Options;

public sealed class AuthRateLimitOptions
{
    public const string SectionName = "RateLimiting:Auth";
    public AuthEndpointRateLimitOptions RegistrationOperations { get; init; } = new() 
    { 
        PermitLimit = 30, 
        WindowSeconds = 900 
    };

    public AuthEndpointRateLimitOptions RegistrationGlobal { get; init; } = new() 
    { 
        PermitLimit = 300, 
        WindowSeconds = 60 
    };

    public AuthEndpointRateLimitOptions EmailVerification { get; init; } = new()
    {
        PermitLimit = 5,
        WindowSeconds = 900
    };

    public AuthEndpointRateLimitOptions PasswordRecovery { get; init; } = new()
    {
        PermitLimit = 5,
        WindowSeconds = 900
    };

    public AuthEndpointRateLimitOptions Login { get; init; } = new()
    {
        PermitLimit = 10,
        WindowSeconds = 60
    };

    public AuthEndpointRateLimitOptions Register { get; init; } = new()
    {
        PermitLimit = 5,
        WindowSeconds = 3600
    };

    public AuthEndpointRateLimitOptions Refresh { get; init; } = new()
    {
        PermitLimit = 30,
        WindowSeconds = 60
    };

    public AuthEndpointRateLimitOptions ChangePassword { get; init; } = new()
    {
        PermitLimit = 5,
        WindowSeconds = 900
    };
}

public sealed class AuthEndpointRateLimitOptions
{
    public int PermitLimit { get; init; }
    public int WindowSeconds { get; init; }
}
