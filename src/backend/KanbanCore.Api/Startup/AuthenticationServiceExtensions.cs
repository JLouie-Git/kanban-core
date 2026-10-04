using KanbanCore.Api.Auth;
using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Api.Startup;

public static class AuthenticationServiceExtensions
{
    public static IServiceCollection AddApiAuthenticationServices(this IServiceCollection services)
    {
        services.AddScoped<CurrentUser>();
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUser>());
        services.AddScoped<RefreshTokenCookie>();
        services.AddScoped<CookieAuthOriginValidator>();
        services.AddScoped<ActiveUserTokenValidator>();
        services.AddScoped<ActiveUserJwtBearerEvents>();
        services.AddSingleton(TimeProvider.System);
        services.AddHostedService<RefreshTokenCleanupHostedService>();
        services.AddHostedService<PasswordRecoveryHostedService>();

        return services;
    }
}
