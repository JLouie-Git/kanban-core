using KanbanCore.Api.Auth;
using KanbanCore.Api.Seeding;
using KanbanCore.Api.Options;
using KanbanCore.Application;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Infrastructure;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence.Seeder;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using System.Text;
using System.Text.Json;


public partial class Program
{
    private const string CorsPolicyName = "KanbanCoreCors";

    private static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        if (builder.Environment.IsProduction())
            builder.Services.AddProductionTransport(builder.Configuration);

        // Check for JWT
        var jwtSection = builder.Configuration.GetSection("Jwt");
        var jwtKey = jwtSection["Key"];
        if (string.IsNullOrWhiteSpace(jwtKey))
        {
            throw new Exception("JWT Key is not configured.");
        }

        var jwtIssuer = jwtSection["Issuer"];
        if (string.IsNullOrWhiteSpace(jwtIssuer))
        {
            throw new Exception("JWT Issuer is not configured.");
        }

        var jwtAudience = jwtSection["Audience"];
        if (string.IsNullOrWhiteSpace(jwtAudience))
        {
            throw new Exception("JWT Audience is not configured.");
        }

        var keyBytes = Encoding.UTF8.GetBytes(jwtKey);

        // JWT Auth
        builder.Services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        }).AddJwtBearer(options =>
        {
            options.EventsType = typeof(ActiveUserJwtBearerEvents);
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = jwtIssuer,
                ValidAudience = jwtAudience,
                IssuerSigningKey = new SymmetricSecurityKey(keyBytes),
                ClockSkew = TimeSpan.FromSeconds(30)
            };
        });

        builder.Services.AddAuthorization();
        builder.Services.AddAuthenticationEmail(builder.Configuration, builder.Environment.IsDevelopment());
        builder.Services.AddOptions<AuthRateLimitOptions>()
            .Bind(builder.Configuration.GetSection(AuthRateLimitOptions.SectionName))
            .Validate(HasValidAuthRateLimitOptions,
                $"{AuthRateLimitOptions.SectionName} must configure positive PermitLimit and WindowSeconds values.")
            .ValidateOnStart();

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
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
            };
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
            options.AddPolicy(AuthRateLimitPolicies.Refresh, context =>
                CreateAuthRateLimiter(context, GetAuthRateLimitOptions(context).Refresh));
            options.AddPolicy(AuthRateLimitPolicies.ChangePassword, context =>
                CreateUserRateLimiter(context, GetAuthRateLimitOptions(context).ChangePassword));
        });
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor |
                ForwardedHeaders.XForwardedProto |
                ForwardedHeaders.XForwardedHost |
                ForwardedHeaders.XForwardedPrefix;
            options.ForwardLimit = 1;

            foreach (var configuredProxy in builder.Configuration
                .GetSection("ForwardedHeaders:KnownProxies")
                .Get<string[]>() ?? [])
            {
                if (!IPAddress.TryParse(configuredProxy, out var proxyAddress))
                    throw new InvalidOperationException(
                        "ForwardedHeaders:KnownProxies contains an invalid IP address.");

                options.KnownProxies.Add(proxyAddress);
            }

            foreach (var configuredNetwork in builder.Configuration
                .GetSection("ForwardedHeaders:KnownNetworks")
                .Get<string[]>() ?? [])
            {
                if (!System.Net.IPNetwork.TryParse(configuredNetwork, out var network))
                    throw new InvalidOperationException(
                        "ForwardedHeaders:KnownNetworks contains an invalid CIDR network.");

                options.KnownIPNetworks.Add(network);
            }
        });
        builder.Services.AddCors(options =>
        {
            var allowedOrigins = builder.Configuration
                .GetSection("Cors:AllowedOrigins")
                .Get<string[]>() ?? [];

            options.AddPolicy(CorsPolicyName, policy =>
            {
                if (allowedOrigins.Length > 0)
                {
                    policy.WithOrigins(allowedOrigins)
                        .AllowAnyHeader()
                        .AllowAnyMethod()
                        .AllowCredentials();
                }
            });
        });

        builder.Services.AddControllers()
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.Converters.Add(
                    new System.Text.Json.Serialization.JsonStringEnumConverter());
            });
        builder.Services.Configure<ApiBehaviorOptions>(options =>
        {
            options.InvalidModelStateResponseFactory = CreateInvalidModelStateResponse;
        });

        builder.Services.AddHttpContextAccessor();

        // Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Name = "Authorization",
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                In = ParameterLocation.Header,
                Description = "Enter '{token}'"
            });

            options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("Bearer", document)] = []
            });
        });

        // API Services
        builder.Services.AddScoped<CurrentUser>();
        builder.Services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUser>());
        builder.Services.AddScoped<RefreshTokenCookie>();
        builder.Services.AddScoped<CookieAuthOriginValidator>();
        builder.Services.AddScoped<ActiveUserTokenValidator>();
        builder.Services.AddScoped<ActiveUserJwtBearerEvents>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddHostedService<RefreshTokenCleanupHostedService>();

        // Layer registrations
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddApplication();

        var app = builder.Build();

        // TEst Seeder
        if (app.Environment.IsDevelopment() &&
            builder.Configuration.GetValue<bool>("Seeding:EnableTestUsers"))
        {
            using var scope = app.Services.CreateScope();

            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

            await TestUserSeeder.SeedAsync(userManager, roleManager);
        }

        // Configure the HTTP request pipeline.
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseExceptionHandler(errorApp =>
        {
            // Exception handling clears response headers; restore the same HSTS policy.
            if (app.Environment.IsProduction())
                errorApp.UseProductionHsts(app.Configuration);

            errorApp.Run(async context =>
            {
                var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;

                context.Response.ContentType = "application/json";

                var statusCode = exception switch
                {
                    NotFoundException => StatusCodes.Status404NotFound,

                    ArgumentException => StatusCodes.Status400BadRequest,
                    InvalidInputException => StatusCodes.Status400BadRequest,
                    IdentityOperationException => StatusCodes.Status400BadRequest,
                    InvalidOperationException => StatusCodes.Status400BadRequest,

                    InvalidCredentialsException => StatusCodes.Status401Unauthorized,
                    UnauthorizedAccessException => StatusCodes.Status403Forbidden,
                    ForbiddenException => StatusCodes.Status403Forbidden,

                    IdentityConflictException => StatusCodes.Status409Conflict,
                    ConflictException => StatusCodes.Status409Conflict,
                    ConcurrencyException => StatusCodes.Status409Conflict,

                    _ => StatusCodes.Status500InternalServerError
                };
                    
                context.Response.StatusCode = statusCode;

                var message = statusCode >= 500 ? "An unexpected error occurred." : exception?.Message ?? "An error occurred.";
                await context.Response.WriteAsJsonAsync(new { error = message });
            });
        });

        app.UseForwardedHeaders();
        if (app.Environment.IsProduction())
            app.UseProductionTransport(app.Configuration);
        app.UseCors(CorsPolicyName);
        if (!app.Environment.IsProduction())
            app.UseHttpsRedirection();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();

        app.MapControllers();

        await app.SeedIdentityAsync();

        app.Run();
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
            HasValidEndpointRateLimitOptions(options.Refresh) &&
            HasValidEndpointRateLimitOptions(options.ChangePassword) &&
            HasValidEndpointRateLimitOptions(options.EmailVerification) &&
            HasValidEndpointRateLimitOptions(options.PasswordRecovery);
    }

    private static bool HasValidEndpointRateLimitOptions(AuthEndpointRateLimitOptions options)
    {
        return options.PermitLimit > 0 && options.WindowSeconds > 0;
    }

    private static IActionResult CreateInvalidModelStateResponse(ActionContext context)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var hasJsonConversionError = context.ModelState.Any(entry =>
            entry.Value?.Errors.Any(IsJsonConversionError) == true);

        foreach (var entry in context.ModelState)
        {
            var fieldName = GetResponseFieldName(entry.Key);
            var messages = entry.Value?.Errors
                .Select(error => GetFriendlyModelStateError(entry.Key, error, hasJsonConversionError))
                .OfType<string>()
                .Where(message => !string.IsNullOrWhiteSpace(message))
                .Distinct()
                .ToArray() ?? [];

            if (messages.Length == 0)
                continue;

            var responseKey = string.IsNullOrWhiteSpace(fieldName) ? "request" : fieldName;
            errors[responseKey] = errors.TryGetValue(responseKey, out var existingMessages)
                ? existingMessages.Concat(messages).Distinct().ToArray()
                : messages;
        }

        if (errors.Count == 0)
        {
            errors["request"] = ["The request body contains invalid data."];
        }

        var problemDetails = new ValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "One or more validation errors occurred.",
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            Instance = context.HttpContext.Request.Path
        };

        return new BadRequestObjectResult(problemDetails)
        {
            ContentTypes = { "application/problem+json" }
        };
    }

    private static string? GetFriendlyModelStateError(
        string modelStateKey,
        ModelError error,
        bool hasJsonConversionError)
    {
        if (hasJsonConversionError &&
            IsRequestRequiredError(modelStateKey, error.ErrorMessage))
        {
            return null;
        }

        if (IsJsonConversionError(error))
        {
            var fieldName = GetResponseFieldName(modelStateKey);
            return fieldName.Equals("request", StringComparison.OrdinalIgnoreCase)
                ? "The request body contains invalid data."
                : "Invalid data format.";
        }

        if (IsRequestRequiredError(modelStateKey, error.ErrorMessage))
            return "Request body is required.";

        return error.ErrorMessage;
    }

    private static bool IsJsonConversionError(ModelError error)
    {
        return error.Exception is JsonException ||
            error.ErrorMessage.Contains("The JSON value could not be converted", StringComparison.Ordinal);
    }

    private static bool IsRequestRequiredError(string modelStateKey, string errorMessage)
    {
        return modelStateKey.Equals("request", StringComparison.OrdinalIgnoreCase) &&
            errorMessage.Equals("The request field is required.", StringComparison.Ordinal);
    }

    private static string GetResponseFieldName(string modelStateKey)
    {
        if (string.IsNullOrWhiteSpace(modelStateKey) || modelStateKey == "$")
            return "request";

        var fieldName = modelStateKey.StartsWith("$.", StringComparison.Ordinal)
            ? modelStateKey[2..]
            : modelStateKey;

        var lastSeparator = fieldName.LastIndexOf('.');
        if (lastSeparator >= 0 && lastSeparator < fieldName.Length - 1)
            fieldName = fieldName[(lastSeparator + 1)..];

        return string.IsNullOrWhiteSpace(fieldName)
            ? "request"
            : char.ToLowerInvariant(fieldName[0]) + fieldName[1..];
    }
}
