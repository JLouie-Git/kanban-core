using KanbanCore.Api.Options;
using KanbanCore.Api.Auth;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;

namespace KanbanCore.Api.Startup;

public static class AuthRateLimitExtensions
{
    public static IServiceCollection AddAuthRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<AuthRateLimitOptions>()
            .Bind(configuration.GetSection(AuthRateLimitOptions.SectionName))
            .Validate(HasValidAuthRateLimitOptions,
                $"{AuthRateLimitOptions.SectionName} must configure positive PermitLimit and WindowSeconds values.")
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context => {
                if (!context.Request.Path.StartsWithSegments("/api/auth/register"))
                    return RateLimitPartition.GetNoLimiter("other-endpoints");
                var limits = GetAuthRateLimitOptions(context).RegistrationGlobal;
                return RateLimitPartition.GetFixedWindowLimiter("registration-global", _ => new FixedWindowRateLimiterOptions {
                    PermitLimit = limits.PermitLimit, Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                    QueueLimit = 0, AutoReplenishment = true
                });
            });

            // Return the retry delay and generic response for rejected requests.
            async ValueTask WriteRateLimitRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken)
            {
                if (context.Lease.TryGetMetadata(
                    MetadataName.RetryAfter,
                    out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(
                        retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                await context.HttpContext.Response.WriteAsJsonAsync(
                    new { error = "Too many requests. Please try again later." },
                    cancellationToken);
            }

            options.OnRejected = WriteRateLimitRejectionAsync;
            options.AddPolicy(AuthRateLimitPolicies.PasswordRecovery, context =>
                CreateAuthRateLimiter(context, GetAuthRateLimitOptions(context).PasswordRecovery));
            options.AddPolicy(AuthRateLimitPolicies.Login, context =>
                CreateAuthRateLimiter(context, GetAuthRateLimitOptions(context).Login));
            options.AddPolicy(AuthRateLimitPolicies.EmailVerification, context =>
                CreateAuthRateLimiter(context, GetAuthRateLimitOptions(context).EmailVerification));
            options.AddPolicy(AuthRateLimitPolicies.EmailVerificationRequest, context =>
                CreateUserRateLimiter(context, GetAuthRateLimitOptions(context).EmailVerification));
            options.AddPolicy(AuthRateLimitPolicies.Register, context =>
                CreateAuthRateLimiter(context, GetAuthRateLimitOptions(context).Register));
            options.AddPolicy(AuthRateLimitPolicies.RegistrationOperations, context =>
                CreateAuthRateLimiter(context, GetAuthRateLimitOptions(context).RegistrationOperations));
            options.AddPolicy(AuthRateLimitPolicies.Refresh, context =>
                CreateAuthRateLimiter(context, GetAuthRateLimitOptions(context).Refresh));
            options.AddPolicy(AuthRateLimitPolicies.ChangePassword, context =>
                CreateUserRateLimiter(context, GetAuthRateLimitOptions(context).ChangePassword));
        });

        return services;
    }

    private static RateLimitPartition<string> CreateAuthRateLimiter(
        HttpContext context,
        AuthEndpointRateLimitOptions options)
    {
        var clientAddress = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(
            clientAddress,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = options.PermitLimit,
                Window = TimeSpan.FromSeconds(options.WindowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    }

    private static RateLimitPartition<string> CreateUserRateLimiter(
        HttpContext context,
        AuthEndpointRateLimitOptions options)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var partitionKey = !string.IsNullOrWhiteSpace(userId)
            ? $"user:{userId}"
            : $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = options.PermitLimit,
                Window = TimeSpan.FromSeconds(options.WindowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    }

    private static AuthRateLimitOptions GetAuthRateLimitOptions(HttpContext context)
    {
        return context.RequestServices
            .GetRequiredService<IOptions<AuthRateLimitOptions>>()
            .Value;
    }

    private static bool HasValidAuthRateLimitOptions(AuthRateLimitOptions options)
    {
        return HasValidEndpointRateLimitOptions(options.Login) &&
            HasValidEndpointRateLimitOptions(options.Register) &&
            HasValidEndpointRateLimitOptions(options.RegistrationOperations) &&
            HasValidEndpointRateLimitOptions(options.RegistrationGlobal) &&
            HasValidEndpointRateLimitOptions(options.Refresh) &&
            HasValidEndpointRateLimitOptions(options.ChangePassword) &&
            HasValidEndpointRateLimitOptions(options.EmailVerification) &&
            HasValidEndpointRateLimitOptions(options.PasswordRecovery);
    }

    private static bool HasValidEndpointRateLimitOptions(AuthEndpointRateLimitOptions options)
    {
        return options.PermitLimit > 0 && options.WindowSeconds > 0;
    }
}
