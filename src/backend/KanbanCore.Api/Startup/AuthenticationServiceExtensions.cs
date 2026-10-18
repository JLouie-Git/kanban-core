using KanbanCore.Api.Auth;
using KanbanCore.Api.HostedServices;
using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Api.Startup;

public static class AuthenticationServiceExtensions
{
    public static IServiceCollection AddApiAuthenticationServices(this IServiceCollection services)
    {
        services.AddScoped<CurrentUser>();
        services.AddScoped<ICurrentUser>(provider => provider.GetRequiredService<CurrentUser>());
        services.AddScoped<RefreshTokenCookie>();
        services.AddScoped<RegistrationCookie>();
        services.AddScoped<CookieAuthOriginValidator>();
        services.AddScoped<ActiveUserTokenValidator>();
        services.AddScoped<ActiveUserJwtBearerEvents>();
        services.AddSingleton(TimeProvider.System);
        services.AddHostedService<RefreshTokenCleanupHostedService>();
        services.AddHostedService<PasswordRecoveryHostedService>();
        services.AddHostedService<RegistrationCleanupHostedService>();
        services.AddHostedService<RegistrationDeliveryHostedService>();

        return services;
    }
}
